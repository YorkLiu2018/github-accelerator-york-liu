using System.Net;
using GitHubAccelerator.Core.Config;
using GitHubAccelerator.Core.Dns;
using GitHubAccelerator.Core.Hosts;
using GitHubAccelerator.Core.Infrastructure;
using GitHubAccelerator.Core.Models;
using GitHubAccelerator.Core.Probing;
using GitHubAccelerator.Core.Services;

namespace GitHubAccelerator.Core.Tests;

public class AcceleratorServiceTests : IDisposable
{
    private static readonly DomainSpec Github = new("github.com", "web", DomainKind.Https, new[] { "140.82.112.3" });
    private static readonly DomainSpec Api = new("api.github.com", "api", DomainKind.Https, new[] { "20.205.243.168" });
    private static readonly DomainSpec Raw = new("raw.githubusercontent.com", "raw", DomainKind.Https, new[] { "185.199.108.133" });
    private static readonly DomainSpec Ssh = new("ssh.github.com", "ssh", DomainKind.Ssh, new[] { "20.205.243.160" });

    private readonly string _root;
    private readonly string _hostsPath;
    private readonly HostsFileManager _hosts;
    private readonly FakeResolver _resolver = new();
    private readonly FakeProbe _probe = new();
    private readonly FakeFlush _flush = new();
    private readonly FakeVerifier _verifier = new();

    public AcceleratorServiceTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "ghaccel-service-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        _hostsPath = Path.Combine(_root, "hosts");
        File.WriteAllText(_hostsPath, "# original\r\n");
        _hosts = new HostsFileManager(_hostsPath, Path.Combine(_root, "backups"), NullLogger.Instance);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public async Task EnableWritesHostsFlushesAndVerifies()
    {
        var service = CreateService(Github, Api, Ssh);

        var result = await service.EnableAsync(new SyncProgress<AccelerationProgress>(), CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.False(result.PartiallySucceeded);
        Assert.NotNull(result.Verification);
        var text = await File.ReadAllTextAsync(_hostsPath);
        Assert.Contains("140.82.112.3 github.com", text);
        Assert.Contains("20.205.243.168 api.github.com", text);
        Assert.Contains("20.205.243.160 ssh.github.com", text);
        Assert.Equal(1, _flush.Calls);
        Assert.Equal(1, _verifier.Calls);
    }

    [Fact]
    public async Task EnableFailsWithoutTouchingHostsWhenNoDomainHasUsableIp()
    {
        _probe.FailedTcp.Add("github.com");
        _probe.FailedTcp.Add("api.github.com");
        var service = CreateService(Github, Api);

        var result = await service.EnableAsync(new SyncProgress<AccelerationProgress>(), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
        Assert.Equal("# original\r\n", await File.ReadAllTextAsync(_hostsPath));
        Assert.Equal(0, _flush.Calls);
        Assert.Equal(0, _verifier.Calls);
    }

    [Fact]
    public async Task EnableReportsPartialWhenGithubFailsButAnotherDomainSucceeds()
    {
        _probe.FailedTcp.Add("github.com");
        var service = CreateService(Github, Api);

        var result = await service.EnableAsync(new SyncProgress<AccelerationProgress>(), CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.True(result.PartiallySucceeded);
        var text = await File.ReadAllTextAsync(_hostsPath);
        Assert.Contains("20.205.243.168 api.github.com", text);
        Assert.DoesNotContain("140.82.112.3 github.com", text);
    }

    [Fact]
    public async Task BlockedDomainDoesNotMakeResultPartial()
    {
        _probe.FailedTls.Add("raw.githubusercontent.com");
        var service = CreateService(Github, Raw);

        var result = await service.EnableAsync(new SyncProgress<AccelerationProgress>(), CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.False(result.PartiallySucceeded);
        var rawOutcome = result.Outcomes.Single(outcome => outcome.Domain.Host == "raw.githubusercontent.com");
        Assert.Equal(ProbeState.TlsFailed, rawOutcome.State);
        var text = await File.ReadAllTextAsync(_hostsPath);
        Assert.Contains("140.82.112.3 github.com", text);
        Assert.DoesNotContain("185.199.108.133 raw.githubusercontent.com", text);
    }

    [Fact]
    public async Task RefreshKeepsPreviousEntryWhenCurrentIpBecomesUnreachable()
    {
        var service = CreateService(Github, Raw);
        await _hosts.ApplyAsync(
            new[]
            {
                new HostsEntry("github.com", IPAddress.Parse("140.82.112.3")),
                new HostsEntry("raw.githubusercontent.com", IPAddress.Parse("185.199.108.133")),
            },
            CancellationToken.None);
        _probe.FailedTcp.Add("raw.githubusercontent.com");

        var result = await service.RefreshAsync(new SyncProgress<AccelerationProgress>(), CancellationToken.None);

        Assert.True(result.Succeeded);
        var text = await File.ReadAllTextAsync(_hostsPath);
        Assert.Contains("185.199.108.133 raw.githubusercontent.com", text);
    }

    [Fact]
    public async Task DisableRemovesManagedBlockAndFlushesDns()
    {
        var service = CreateService(Github);
        await service.EnableAsync(new SyncProgress<AccelerationProgress>(), CancellationToken.None);
        _flush.Calls = 0;

        var ok = await service.DisableAsync(CancellationToken.None);

        Assert.True(ok);
        Assert.Equal("# original\r\n", await File.ReadAllTextAsync(_hostsPath));
        Assert.Equal(1, _flush.Calls);
    }

    [Fact]
    public async Task EnableFailsWhenHostsFileIsLocked()
    {
        var service = CreateService(Github);

        using (new FileStream(_hostsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var result = await service.EnableAsync(new SyncProgress<AccelerationProgress>(), CancellationToken.None);
            Assert.False(result.Succeeded);
            Assert.False(string.IsNullOrWhiteSpace(result.Error));
        }

        Assert.Equal(0, _flush.Calls);
        Assert.Equal(0, _verifier.Calls);
    }

    [Fact]
    public async Task RefreshDoesNotRewriteHostsWhenSelectedIpsAreUnchanged()
    {
        var service = CreateService(Github, Api);
        var enable = await service.EnableAsync(new SyncProgress<AccelerationProgress>(), CancellationToken.None);
        Assert.True(enable.Succeeded);

        var backupDirectory = Path.Combine(_root, "backups");
        var before = File.GetLastWriteTimeUtc(_hostsPath);
        var backupsBefore = Directory.GetFiles(backupDirectory, "hosts-*.bak").Length;

        await Task.Delay(50);
        var refresh = await service.RefreshAsync(new SyncProgress<AccelerationProgress>(), CancellationToken.None);

        Assert.True(refresh.Succeeded);
        Assert.Equal(before, File.GetLastWriteTimeUtc(_hostsPath));
        Assert.Equal(backupsBefore, Directory.GetFiles(backupDirectory, "hosts-*.bak").Length);
    }

    [Fact]
    public async Task RefreshKeepsFailedCurrentIpForOneCycleThenReplacesOnSecond()
    {
        var service = CreateService(Github);
        await _hosts.ApplyAsync(
            new[] { new HostsEntry("github.com", IPAddress.Parse("140.82.112.3")) },
            CancellationToken.None);

        _resolver.Answers["github.com"] = new[]
        {
            IPAddress.Parse("140.82.112.3"),
            IPAddress.Parse("140.82.112.4"),
        };
        _probe.FailedTlsIps.Add(IPAddress.Parse("140.82.112.3"));

        var first = await service.RefreshAsync(new SyncProgress<AccelerationProgress>(), CancellationToken.None);
        Assert.True(first.Succeeded);
        Assert.Contains("140.82.112.3 github.com", await File.ReadAllTextAsync(_hostsPath));

        var second = await service.RefreshAsync(new SyncProgress<AccelerationProgress>(), CancellationToken.None);
        Assert.True(second.Succeeded);
        Assert.Contains("140.82.112.4 github.com", await File.ReadAllTextAsync(_hostsPath));
    }

    [Fact]
    public async Task ProgressReportsResolveAndProbeStages()
    {
        var service = CreateService(Github, Api);
        var progress = new SyncProgress<AccelerationProgress>();

        await service.EnableAsync(progress, CancellationToken.None);

        Assert.Contains(progress.Items, item => item.Stage.Contains("获取候选 IP"));
        Assert.Contains(progress.Items, item => item.Stage.Contains("测速"));
    }

    private AcceleratorService CreateService(params DomainSpec[] domains) =>
        new(
            _resolver,
            _probe,
            _hosts,
            _flush,
            _verifier,
            NullLogger.Instance,
            new AppConfig { EnableIpv6 = false },
            domains);

    private sealed class SyncProgress<T> : IProgress<T>
    {
        private readonly object _lock = new();

        public List<T> Items { get; } = new();

        public void Report(T value)
        {
            lock (_lock)
            {
                Items.Add(value);
            }
        }
    }

    private sealed class FakeResolver : IIpResolver
    {
        public Dictionary<string, IReadOnlyList<IPAddress>> Answers { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Task<IReadOnlyList<IPAddress>> ResolveAsync(DomainSpec domain, bool includeIpv6, CancellationToken ct)
        {
            if (Answers.TryGetValue(domain.Host, out var answers))
            {
                return Task.FromResult(answers);
            }

            IReadOnlyList<IPAddress> seeds = domain.SeedIps
                .Select(IPAddress.Parse)
                .Take(1)
                .ToArray();
            return Task.FromResult(seeds);
        }
    }

    private sealed class FakeProbe : IIpProbe
    {
        public HashSet<string> FailedTcp { get; } = new(StringComparer.OrdinalIgnoreCase);

        public HashSet<string> FailedTls { get; } = new(StringComparer.OrdinalIgnoreCase);

        public HashSet<IPAddress> FailedTcpIps { get; } = new();

        public HashSet<IPAddress> FailedTlsIps { get; } = new();

        public Task<IpProbeResult> ProbeHttpsAsync(DomainSpec domain, IPAddress ip, CancellationToken ct)
        {
            if (FailedTcp.Contains(domain.Host) || FailedTcpIps.Contains(ip))
            {
                return Task.FromResult(new IpProbeResult(domain.Host, ip, ProbeState.TcpFailed, 0, 0, 0));
            }

            if (FailedTls.Contains(domain.Host) || FailedTlsIps.Contains(ip))
            {
                return Task.FromResult(new IpProbeResult(domain.Host, ip, ProbeState.TlsFailed, 20, 0, 20));
            }

            var state = domain.Kind == DomainKind.Ssh ? ProbeState.SshBannerOk : ProbeState.Ok;
            return Task.FromResult(new IpProbeResult(domain.Host, ip, state, 10, 10, 40));
        }

        public Task<bool> ProbePort22Async(IPAddress ip, CancellationToken ct) => Task.FromResult(true);
    }

    private sealed class FakeFlush : IDnsFlushService
    {
        public int Calls { get; set; }

        public Task<bool> FlushAsync(CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(true);
        }
    }

    private sealed class FakeVerifier : IHttpVerifier
    {
        public int Calls { get; set; }

        public Task<IReadOnlyList<VerifyCheck>> VerifyAsync(CancellationToken ct)
        {
            Calls++;
            IReadOnlyList<VerifyCheck> checks = new[]
            {
                new VerifyCheck("https://github.com/robots.txt", true, 200, 10, null),
            };
            return Task.FromResult(checks);
        }
    }
}
