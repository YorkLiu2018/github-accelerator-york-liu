using System.Net;
using GitHubAccelerator.Core.Models;
using GitHubAccelerator.Core.Probing;

namespace GitHubAccelerator.Core.Tests;

public class HostsUpdatePlannerTests
{
    private static readonly DomainSpec Github = new(
        "github.com", "web", DomainKind.Https, new[] { "140.82.112.3" });

    private static readonly DomainSpec Raw = new(
        "raw.githubusercontent.com", "raw", DomainKind.Https, new[] { "185.199.108.133" });

    private static readonly DomainSpec Ssh = new(
        "ssh.github.com", "ssh", DomainKind.Ssh, new[] { "20.205.243.160" });

    private static readonly DomainSpec[] Domains = { Github, Raw, Ssh };

    [Fact]
    public void WritesSelectedAddressesInCatalogOrder()
    {
        var outcomes = new[]
        {
            Outcome(Github, "140.82.112.3", ProbeState.Ok),
            Outcome(Raw, "185.199.108.133", ProbeState.Ok),
            Outcome(Ssh, "20.205.243.160", ProbeState.SshBannerOk),
        };

        var entries = HostsUpdatePlanner.Plan(Domains, outcomes, new Dictionary<string, IPAddress>());

        Assert.Equal(new[] { "github.com", "raw.githubusercontent.com", "ssh.github.com" }, entries.Select(e => e.Host));
        Assert.Equal("140.82.112.3", entries[0].Address.ToString());
    }

    [Fact]
    public void KeepsCurrentEntryWhenNoValidCandidateIsAvailable()
    {
        var outcomes = new[]
        {
            new DomainProbeOutcome(Raw, ProbeState.TlsFailed, null, null, 4, 0, "屏蔽"),
        };
        var current = new Dictionary<string, IPAddress>(StringComparer.OrdinalIgnoreCase)
        {
            ["raw.githubusercontent.com"] = IPAddress.Parse("185.199.109.133"),
        };

        var entries = HostsUpdatePlanner.Plan(new[] { Raw }, outcomes, current);

        Assert.Single(entries);
        Assert.Equal("185.199.109.133", entries[0].Address.ToString());
    }

    [Fact]
    public void SkipsDomainWhenNeitherSelectedNorCurrentExists()
    {
        var outcomes = new[]
        {
            new DomainProbeOutcome(Raw, ProbeState.TlsFailed, null, null, 4, 0, "屏蔽"),
        };

        var entries = HostsUpdatePlanner.Plan(new[] { Raw }, outcomes, new Dictionary<string, IPAddress>());

        Assert.Empty(entries);
    }

    [Fact]
    public void UsesCurrentEntryWhenOutcomeIsMissing()
    {
        var current = new Dictionary<string, IPAddress>(StringComparer.OrdinalIgnoreCase)
        {
            ["github.com"] = IPAddress.Parse("140.82.112.9"),
        };

        var entries = HostsUpdatePlanner.Plan(new[] { Github }, Array.Empty<DomainProbeOutcome>(), current);

        Assert.Single(entries);
        Assert.Equal("140.82.112.9", entries[0].Address.ToString());
    }

    private static DomainProbeOutcome Outcome(DomainSpec domain, string ip, ProbeState state) =>
        new(domain, state, IPAddress.Parse(ip), 50, 2, 1, "ok");
}
