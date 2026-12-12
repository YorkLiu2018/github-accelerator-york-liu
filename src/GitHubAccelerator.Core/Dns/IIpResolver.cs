using System.Net;
using GitHubAccelerator.Core.Models;

namespace GitHubAccelerator.Core.Dns;

public interface IIpResolver
{
    Task<IReadOnlyList<IPAddress>> ResolveAsync(DomainSpec domain, bool includeIpv6, CancellationToken ct);
}

public sealed record DohSource(string Name, string BaseUrl, bool Optional = false);
