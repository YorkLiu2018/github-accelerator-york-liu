using System.Net;
using System.Net.Sockets;
using GitHubAccelerator.Core.Models;

namespace GitHubAccelerator.Core.Probing;

public static class SelectionRules
{
    public const double Ipv6ImprovementThreshold = 0.9;
    public const double HysteresisThreshold = 0.8;

    public static DomainProbeOutcome Select(
        DomainSpec domain,
        IReadOnlyList<IpProbeResult> results,
        IReadOnlyDictionary<IPAddress, bool>? port22 = null,
        IPAddress? currentAddress = null,
        bool forceKeepCurrent = false)
    {
        if (forceKeepCurrent && currentAddress is not null)
        {
            var current = results.FirstOrDefault(result => result.Address.Equals(currentAddress));
            var successState = domain.Kind == DomainKind.Ssh ? ProbeState.SshBannerOk : ProbeState.Ok;
            var validCount = results.Count(result => result.State == successState);
            var state = current?.State
                ?? (domain.Kind == DomainKind.Ssh ? ProbeState.SshFailed : ProbeState.TcpFailed);

            return new DomainProbeOutcome(
                domain,
                state,
                currentAddress,
                current?.TotalMs,
                results.Count,
                validCount,
                "保留当前 IP（连续失败 1/2 次）");
        }

        if (domain.Kind == DomainKind.Ssh)
        {
            return SelectSsh(domain, results, currentAddress);
        }

        var valid = results.Where(result => result.State == ProbeState.Ok).ToList();

        if (port22 is not null
            && domain.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
            && valid.Count > 0)
        {
            var withPort22 = valid
                .Where(result => port22.TryGetValue(result.Address, out var available) && available)
                .ToList();
            if (withPort22.Count > 0)
            {
                valid = withPort22;
            }
        }

        var best = ChooseBest(valid);
        if (best is null)
        {
            var tlsAttempted = results.Any(result => result.State == ProbeState.TlsFailed);
            var state = tlsAttempted ? ProbeState.TlsFailed : ProbeState.TcpFailed;
            var message = tlsAttempted
                ? $"全部 {results.Count} 个候选 TLS 失败（疑似网络屏蔽）"
                : $"全部 {results.Count} 个候选不可达";
            return new DomainProbeOutcome(domain, state, null, null, results.Count, 0, message);
        }

        var keptCurrent = false;
        if (currentAddress is not null)
        {
            var current = valid.FirstOrDefault(result => result.Address.Equals(currentAddress));
            if (current is not null
                && !best.Address.Equals(currentAddress)
                && best.TotalMs >= current.TotalMs * HysteresisThreshold)
            {
                best = current;
                keptCurrent = true;
            }
        }

        var selectedMessage = keptCurrent
            ? "保持当前 IP（新候选提升不足 20%）"
            : $"最优 {best.TotalMs}ms";
        return new DomainProbeOutcome(
            domain,
            ProbeState.Ok,
            best.Address,
            best.TotalMs,
            results.Count,
            valid.Count,
            selectedMessage);
    }

    private static DomainProbeOutcome SelectSsh(
        DomainSpec domain,
        IReadOnlyList<IpProbeResult> results,
        IPAddress? currentAddress)
    {
        var valid = results
            .Where(result => result.State == ProbeState.SshBannerOk)
            .OrderBy(result => result.TotalMs)
            .ToList();

        if (valid.Count == 0)
        {
            return new DomainProbeOutcome(
                domain,
                ProbeState.SshFailed,
                null,
                null,
                results.Count,
                0,
                "SSH banner 未收到");
        }

        var best = valid[0];
        var keptCurrent = false;
        if (currentAddress is not null)
        {
            var current = valid.FirstOrDefault(result => result.Address.Equals(currentAddress));
            if (current is not null
                && !best.Address.Equals(currentAddress)
                && best.TotalMs >= current.TotalMs * HysteresisThreshold)
            {
                best = current;
                keptCurrent = true;
            }
        }

        return new DomainProbeOutcome(
            domain,
            ProbeState.SshBannerOk,
            best.Address,
            best.TotalMs,
            results.Count,
            valid.Count,
            keptCurrent ? "保持当前 IP（新候选提升不足 20%）" : $"最优 {best.TotalMs}ms");
    }

    private static IpProbeResult? ChooseBest(IReadOnlyList<IpProbeResult> valid)
    {
        if (valid.Count == 0)
        {
            return null;
        }

        var ipv4 = valid
            .Where(result => result.Address.AddressFamily == AddressFamily.InterNetwork)
            .OrderBy(result => result.TotalMs)
            .FirstOrDefault();

        var ipv6 = valid
            .Where(result => result.Address.AddressFamily == AddressFamily.InterNetworkV6)
            .OrderBy(result => result.TotalMs)
            .FirstOrDefault();

        if (ipv4 is null)
        {
            return ipv6 ?? valid.OrderBy(result => result.TotalMs).First();
        }

        if (ipv6 is null)
        {
            return ipv4;
        }

        return ipv6.TotalMs < ipv4.TotalMs * Ipv6ImprovementThreshold ? ipv6 : ipv4;
    }
}
