namespace GitHubAccelerator.Core.Models;

public enum DomainKind
{
    Https,
    Ssh,
}

/// <summary>
/// A GitHub host that can be accelerated through a hosts entry.
/// Seed IPs are candidates only; they must pass TLS validation before use.
/// </summary>
public sealed record DomainSpec(
    string Host,
    string Purpose,
    DomainKind Kind,
    IReadOnlyList<string> SeedIps);
