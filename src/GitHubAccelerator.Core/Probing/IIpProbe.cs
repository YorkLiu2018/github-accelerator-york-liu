using System.Net;
using GitHubAccelerator.Core.Models;

namespace GitHubAccelerator.Core.Probing;

public interface IIpProbe
{
    Task<IpProbeResult> ProbeHttpsAsync(DomainSpec domain, IPAddress ip, CancellationToken ct);

    Task<bool> ProbePort22Async(IPAddress ip, CancellationToken ct);
}
