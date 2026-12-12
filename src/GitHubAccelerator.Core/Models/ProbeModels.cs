using System.Net;

namespace GitHubAccelerator.Core.Models;

public enum ProbeState
{
    Ok,
    TlsFailed,
    TcpFailed,
    SshBannerOk,
    SshFailed,
}

public sealed record IpProbeResult(
    string Host,
    IPAddress Address,
    ProbeState State,
    long TcpMs,
    long TlsMs,
    long TotalMs);

public sealed record DomainProbeOutcome(
    DomainSpec Domain,
    ProbeState State,
    IPAddress? SelectedAddress,
    long? LatencyMs,
    int CandidateCount,
    int ValidCount,
    string Message)
{
    public bool IsAccelerated => State is ProbeState.Ok or ProbeState.SshBannerOk;
}
