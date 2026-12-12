using System.Collections.Concurrent;
using System.Net;
using GitHubAccelerator.Core.Config;
using GitHubAccelerator.Core.Dns;
using GitHubAccelerator.Core.Hosts;
using GitHubAccelerator.Core.Infrastructure;
using GitHubAccelerator.Core.Models;
using GitHubAccelerator.Core.Probing;

namespace GitHubAccelerator.Core.Services;

public sealed class AcceleratorService
{
    private const int ProbeConcurrency = 16;

    private static readonly IReadOnlyDictionary<string, IPAddress> EmptyEntries =
        new Dictionary<string, IPAddress>(StringComparer.OrdinalIgnoreCase);

    private readonly IIpResolver _resolver;
    private readonly IIpProbe _probe;
    private readonly HostsFileManager _hosts;
    private readonly IDnsFlushService _flush;
    private readonly IHttpVerifier _verifier;
    private readonly IAppLogger _logger;
    private readonly AppConfig _config;
    private readonly IReadOnlyList<DomainSpec> _domains;
    private readonly ConcurrentDictionary<string, int> _consecutiveCurrentFailures =
        new(StringComparer.OrdinalIgnoreCase);

    public AcceleratorService(
        IIpResolver resolver,
        IIpProbe probe,
        HostsFileManager hosts,
        IDnsFlushService flush,
        IHttpVerifier verifier,
        IAppLogger logger,
        AppConfig? config = null,
        IReadOnlyList<DomainSpec>? domains = null)
    {
        _resolver = resolver;
        _probe = probe;
        _hosts = hosts;
        _flush = flush;
        _verifier = verifier;
        _logger = logger;
        _config = config ?? new AppConfig();
        _domains = domains ?? DomainCatalog.All;
    }

    public async Task<AccelerationResult> EnableAsync(
        IProgress<AccelerationProgress>? progress,
        CancellationToken ct)
    {
        var outcomes = await ProbeAllAsync(progress, ct).ConfigureAwait(false);
        var entries = HostsUpdatePlanner.Plan(_domains, outcomes, EmptyEntries);
        if (entries.Count == 0)
        {
            return new AccelerationResult(false, false, outcomes, null, "没有可用的候选 IP，未修改 hosts。");
        }

        return await WriteAndVerifyAsync(outcomes, entries, progress, ct).ConfigureAwait(false);
    }

    public async Task<AccelerationResult> RefreshAsync(
        IProgress<AccelerationProgress>? progress,
        CancellationToken ct)
    {
        var currentEntries = _hosts.ReadManagedEntries();
        var current = new Dictionary<string, IPAddress>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in currentEntries)
        {
            current[entry.Host] = entry.Address;
        }

        var outcomes = await ProbeAllAsync(progress, ct, current).ConfigureAwait(false);
        var entries = HostsUpdatePlanner.Plan(_domains, outcomes, current);
        if (entries.Count == 0)
        {
            return new AccelerationResult(false, false, outcomes, null, "没有可用候选且无现有配置，未修改 hosts。");
        }

        if (SameEntries(entries, currentEntries))
        {
            _logger.Info("候选 IP 无变化，跳过 hosts 写入");
            progress?.Report(new AccelerationProgress(1, 1, "验证"));
            var verification = await VerifySafelyAsync(ct).ConfigureAwait(false);
            return BuildResult(true, outcomes, verification, null);
        }

        return await WriteAndVerifyAsync(outcomes, entries, progress, ct).ConfigureAwait(false);
    }

    public async Task<bool> DisableAsync(CancellationToken ct)
    {
        var restore = await _hosts.RestoreAsync(ct).ConfigureAwait(false);
        if (!restore.Success)
        {
            _logger.Error($"还原 hosts 失败: {restore.Error}");
            return false;
        }

        await _flush.FlushAsync(ct).ConfigureAwait(false);
        return true;
    }

    public async Task<IReadOnlyList<DomainProbeOutcome>> ProbeAllAsync(
        IProgress<AccelerationProgress>? progress,
        CancellationToken ct,
        IReadOnlyDictionary<string, IPAddress>? current = null)
    {
        var candidates = new ConcurrentDictionary<string, IReadOnlyList<IPAddress>>(StringComparer.OrdinalIgnoreCase);
        var resolveCompleted = 0;

        var resolveTasks = _domains.Select(async domain =>
        {
            var ips = await _resolver
                .ResolveAsync(domain, _config.EnableIpv6, ct)
                .ConfigureAwait(false);
            candidates[domain.Host] = ips;

            var completed = Interlocked.Increment(ref resolveCompleted);
            progress?.Report(new AccelerationProgress(completed, _domains.Count, "获取候选 IP"));
        }).ToList();

        await Task.WhenAll(resolveTasks).ConfigureAwait(false);

        if (current is not null)
        {
            foreach (var domain in _domains)
            {
                if (!current.TryGetValue(domain.Host, out var currentIp))
                {
                    continue;
                }

                var domainCandidates = candidates.TryGetValue(domain.Host, out var existing)
                    ? existing.ToList()
                    : new List<IPAddress>();
                if (!domainCandidates.Contains(currentIp))
                {
                    domainCandidates.Add(currentIp);
                }

                candidates[domain.Host] = domainCandidates;
            }
        }

        var probeJobs = new List<(DomainSpec Domain, IPAddress Ip)>();
        foreach (var domain in _domains)
        {
            if (candidates.TryGetValue(domain.Host, out var ips))
            {
                probeJobs.AddRange(ips.Select(ip => (domain, ip)));
            }
        }

        var probeResults = new ConcurrentDictionary<(string Host, IPAddress Ip), IpProbeResult>();
        using var semaphore = new SemaphoreSlim(ProbeConcurrency);
        var probeCompleted = 0;

        var probeTasks = probeJobs.Select(async job =>
        {
            await semaphore.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var result = await _probe.ProbeHttpsAsync(job.Domain, job.Ip, ct).ConfigureAwait(false);
                probeResults[(job.Domain.Host, job.Ip)] = result;

                var completed = Interlocked.Increment(ref probeCompleted);
                progress?.Report(new AccelerationProgress(completed, probeJobs.Count, "正在测速"));
            }
            finally
            {
                semaphore.Release();
            }
        }).ToList();

        await Task.WhenAll(probeTasks).ConfigureAwait(false);

        var outcomes = new List<DomainProbeOutcome>(_domains.Count);
        foreach (var domain in _domains)
        {
            var domainResults = probeJobs
                .Where(job => job.Domain.Host.Equals(domain.Host, StringComparison.OrdinalIgnoreCase))
                .Select(job => probeResults[(job.Domain.Host, job.Ip)])
                .ToList();

            IReadOnlyDictionary<IPAddress, bool>? port22 = null;
            if (domain.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
            {
                var validAddresses = domainResults
                    .Where(result => result.State == ProbeState.Ok)
                    .Select(result => result.Address)
                    .ToList();

                var port22Results = new ConcurrentDictionary<IPAddress, bool>();
                var port22Tasks = validAddresses.Select(async address =>
                {
                    port22Results[address] = await _probe.ProbePort22Async(address, ct).ConfigureAwait(false);
                }).ToList();

                await Task.WhenAll(port22Tasks).ConfigureAwait(false);
                port22 = port22Results;
            }

            IPAddress? currentAddress = null;
            if (current is not null && current.TryGetValue(domain.Host, out var existing))
            {
                currentAddress = existing;
            }

            var forceKeepCurrent = false;
            if (currentAddress is not null)
            {
                var currentResult = domainResults.FirstOrDefault(result => result.Address.Equals(currentAddress));
                var currentOk = domain.Kind == DomainKind.Ssh
                    ? currentResult?.State == ProbeState.SshBannerOk
                    : currentResult?.State == ProbeState.Ok;

                if (currentOk)
                {
                    _consecutiveCurrentFailures[domain.Host] = 0;
                }
                else
                {
                    var failures = _consecutiveCurrentFailures.AddOrUpdate(
                        domain.Host,
                        addValue: 1,
                        updateValueFactory: (_, value) => value + 1);
                    forceKeepCurrent = failures < 2;
                }
            }

            var outcome = SelectionRules.Select(domain, domainResults, port22, currentAddress, forceKeepCurrent);
            if (currentAddress is not null
                && outcome.SelectedAddress is not null
                && !outcome.SelectedAddress.Equals(currentAddress))
            {
                _consecutiveCurrentFailures[domain.Host] = 0;
            }

            outcomes.Add(outcome);
        }

        return outcomes;
    }

    private async Task<AccelerationResult> WriteAndVerifyAsync(
        IReadOnlyList<DomainProbeOutcome> outcomes,
        IReadOnlyList<HostsEntry> entries,
        IProgress<AccelerationProgress>? progress,
        CancellationToken ct)
    {
        progress?.Report(new AccelerationProgress(0, 1, "写入 hosts"));
        var apply = await _hosts.ApplyAsync(entries, ct).ConfigureAwait(false);
        if (!apply.Success)
        {
            return BuildResult(false, outcomes, null, apply.Error ?? "写入 hosts 失败");
        }

        progress?.Report(new AccelerationProgress(1, 1, "刷新 DNS"));
        try
        {
            if (!await _flush.FlushAsync(ct).ConfigureAwait(false))
            {
                _logger.Warn("DNS 缓存刷新失败，但 hosts 已更新");
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Warn($"刷新 DNS 缓存异常（hosts 已更新）: {ex.Message}");
        }

        progress?.Report(new AccelerationProgress(1, 1, "验证"));
        var verification = await VerifySafelyAsync(ct).ConfigureAwait(false);
        return BuildResult(true, outcomes, verification, null);
    }

    private static bool SameEntries(
        IReadOnlyList<HostsEntry> entries,
        IReadOnlyList<HostsEntry> currentEntries)
    {
        if (entries.Count != currentEntries.Count)
        {
            return false;
        }

        var current = new Dictionary<string, IPAddress>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in currentEntries)
        {
            current[entry.Host] = entry.Address;
        }

        return current.Count == entries.Count
            && entries.All(entry => current.TryGetValue(entry.Host, out var address) && address.Equals(entry.Address));
    }

    private async Task<IReadOnlyList<VerifyCheck>?> VerifySafelyAsync(CancellationToken ct)
    {
        try
        {
            var verification = await _verifier.VerifyAsync(ct).ConfigureAwait(false);
            foreach (var check in verification.Where(check => !check.Success))
            {
                _logger.Warn($"验证失败 {check.Url}: {check.Error ?? check.StatusCode?.ToString() ?? "未知原因"}");
            }

            return verification;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Warn($"连通性验证异常（hosts 已更新）: {ex.Message}");
            return null;
        }
    }

    private static AccelerationResult BuildResult(
        bool succeeded,
        IReadOnlyList<DomainProbeOutcome> outcomes,
        IReadOnlyList<VerifyCheck>? verification,
        string? error)
    {
        var anyAccelerated = outcomes.Any(outcome => outcome.IsAccelerated);
        var core = outcomes.FirstOrDefault(outcome =>
            outcome.Domain.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase));
        var coreOk = core?.IsAccelerated == true;
        var unexpectedFailure = outcomes.Any(outcome => outcome.ValidCount > 0 && !outcome.IsAccelerated);
        var partiallySucceeded = succeeded && anyAccelerated && (!coreOk || unexpectedFailure);

        return new AccelerationResult(succeeded, partiallySucceeded, outcomes, verification, error);
    }
}
