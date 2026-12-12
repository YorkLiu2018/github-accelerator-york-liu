using System.Net;

namespace GitHubAccelerator.Core.Models;

public sealed record HostsEntry(string Host, IPAddress Address)
{
    public override string ToString() => $"{Address} {Host}";
}
