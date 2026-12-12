using System.Net;
using GitHubAccelerator.Core.Models;
using GitHubAccelerator.Core.Probing;

namespace GitHubAccelerator.Core.Tests;

public class SelectionRulesTests
{
    private static readonly DomainSpec Github = new(
        "github.com", "web", DomainKind.Https,
        new[] { "140.82.112.3" });

    private static readonly DomainSpec Raw = new(
        "raw.githubusercontent.com", "raw", DomainKind.Https,
        new[] { "185.199.108.133" });

    private static readonly DomainSpec Ssh = new(
        "ssh.github.com", "ssh", DomainKind.Ssh,
        new[] { "20.205.243.160" });

    [Fact]
    public void SelectsFastestIpv4Candidate()
    {
        var results = new[]
        {
            Ok("140.82.112.3", tcp: 20, tls: 80),
            Ok("140.82.112.4", tcp: 20, tls: 30),
        };

        var outcome = SelectionRules.Select(Github, results);

        Assert.Equal("140.82.112.4", outcome.SelectedAddress!.ToString());
        Assert.Equal(50, outcome.LatencyMs);
        Assert.Equal(ProbeState.Ok, outcome.State);
        Assert.True(outcome.IsAccelerated);
        Assert.Equal(2, outcome.ValidCount);
    }

    [Fact]
    public void PrefersIpv4WhenIpv6IsOnlyFivePercentFaster()
    {
        var results = new[]
        {
            Ok("140.82.112.3", tcp: 20, tls: 80),
            Ok("2606:50c0:8000::154", tcp: 20, tls: 75),
        };

        var outcome = SelectionRules.Select(Github, results);

        Assert.Equal("140.82.112.3", outcome.SelectedAddress!.ToString());
    }

    [Fact]
    public void SelectsIpv6WhenAtLeastTenPercentFaster()
    {
        var results = new[]
        {
            Ok("140.82.112.3", tcp: 20, tls: 80),
            Ok("2606:50c0:8000::154", tcp: 20, tls: 60),
        };

        var outcome = SelectionRules.Select(Github, results);

        Assert.Equal("2606:50c0:8000::154", outcome.SelectedAddress!.ToString());
    }

    [Fact]
    public void MarksTlsFailedWhenTcpConnectedButTlsDidNot()
    {
        var results = new[]
        {
            new IpProbeResult("raw.githubusercontent.com", IPAddress.Parse("185.199.108.133"), ProbeState.TlsFailed, 20, 0, 20),
            new IpProbeResult("raw.githubusercontent.com", IPAddress.Parse("185.199.109.133"), ProbeState.TlsFailed, 25, 0, 25),
        };

        var outcome = SelectionRules.Select(Raw, results);

        Assert.Null(outcome.SelectedAddress);
        Assert.Equal(ProbeState.TlsFailed, outcome.State);
        Assert.False(outcome.IsAccelerated);
        Assert.Equal(0, outcome.ValidCount);
        Assert.Contains("屏蔽", outcome.Message);
    }

    [Fact]
    public void MarksTcpFailedWhenNothingConnected()
    {
        var results = new[]
        {
            new IpProbeResult("github.com", IPAddress.Parse("140.82.112.3"), ProbeState.TcpFailed, 0, 0, 0),
        };

        var outcome = SelectionRules.Select(Github, results);

        Assert.Equal(ProbeState.TcpFailed, outcome.State);
        Assert.Null(outcome.SelectedAddress);
        Assert.Contains("不可达", outcome.Message);
    }

    [Fact]
    public void EmptyCandidatesAreTcpFailed()
    {
        var outcome = SelectionRules.Select(Github, Array.Empty<IpProbeResult>());

        Assert.Equal(ProbeState.TcpFailed, outcome.State);
        Assert.Null(outcome.SelectedAddress);
    }

    [Fact]
    public void GithubPrefersCandidateThatAlsoSupportsPort22()
    {
        var fast = Ok("140.82.112.3", tcp: 20, tls: 30);
        var slowerButSsh = Ok("140.82.112.4", tcp: 20, tls: 40);
        var port22 = new Dictionary<IPAddress, bool>
        {
            [fast.Address] = false,
            [slowerButSsh.Address] = true,
        };

        var outcome = SelectionRules.Select(Github, new[] { fast, slowerButSsh }, port22);

        Assert.Equal("140.82.112.4", outcome.SelectedAddress!.ToString());
    }

    [Fact]
    public void GithubFallsBackToBest443WhenNoCandidateSupportsPort22()
    {
        var fast = Ok("140.82.112.3", tcp: 20, tls: 30);
        var slower = Ok("140.82.112.4", tcp: 20, tls: 40);
        var port22 = new Dictionary<IPAddress, bool>
        {
            [fast.Address] = false,
            [slower.Address] = false,
        };

        var outcome = SelectionRules.Select(Github, new[] { fast, slower }, port22);

        Assert.Equal("140.82.112.3", outcome.SelectedAddress!.ToString());
    }

    [Fact]
    public void HysteresisKeepsCurrentIpWhenImprovementIsUnderTwentyPercent()
    {
        var current = Ok("140.82.112.3", tcp: 20, tls: 80);
        var candidate = Ok("140.82.112.4", tcp: 20, tls: 65);

        var outcome = SelectionRules.Select(Github, new[] { current, candidate }, null, current.Address);

        Assert.Equal("140.82.112.3", outcome.SelectedAddress!.ToString());
        Assert.Contains("保持当前", outcome.Message);
    }

    [Fact]
    public void HysteresisReplacesCurrentIpWhenImprovementExceedsTwentyPercent()
    {
        var current = Ok("140.82.112.3", tcp: 20, tls: 80);
        var candidate = Ok("140.82.112.4", tcp: 20, tls: 50);

        var outcome = SelectionRules.Select(Github, new[] { current, candidate }, null, current.Address);

        Assert.Equal("140.82.112.4", outcome.SelectedAddress!.ToString());
    }

    [Fact]
    public void ForceKeepCurrentReturnsTheFailedCurrentAddressWithWarning()
    {
        var current = new IpProbeResult("github.com", IPAddress.Parse("140.82.112.3"), ProbeState.TlsFailed, 20, 0, 20);
        var candidate = Ok("140.82.112.4", tcp: 20, tls: 30);

        var outcome = SelectionRules.Select(
            Github,
            new[] { current, candidate },
            port22: null,
            currentAddress: current.Address,
            forceKeepCurrent: true);

        Assert.Equal("140.82.112.3", outcome.SelectedAddress!.ToString());
        Assert.Equal(ProbeState.TlsFailed, outcome.State);
        Assert.Contains("保留当前", outcome.Message);
    }

    [Fact]
    public void HysteresisReplacesCurrentIpWhenItIsNoLongerValid()
    {
        var current = new IpProbeResult("github.com", IPAddress.Parse("140.82.112.3"), ProbeState.TlsFailed, 20, 0, 20);
        var candidate = Ok("140.82.112.4", tcp: 20, tls: 200);

        var outcome = SelectionRules.Select(Github, new[] { current, candidate }, null, current.Address);

        Assert.Equal("140.82.112.4", outcome.SelectedAddress!.ToString());
    }

    [Fact]
    public void SshSelectsLowestLatencyBannerResponder()
    {
        var results = new[]
        {
            new IpProbeResult("ssh.github.com", IPAddress.Parse("20.205.243.160"), ProbeState.SshBannerOk, 40, 0, 40),
            new IpProbeResult("ssh.github.com", IPAddress.Parse("140.82.112.35"), ProbeState.SshBannerOk, 80, 0, 80),
        };

        var outcome = SelectionRules.Select(Ssh, results);

        Assert.Equal(ProbeState.SshBannerOk, outcome.State);
        Assert.Equal("20.205.243.160", outcome.SelectedAddress!.ToString());
        Assert.Equal(40, outcome.LatencyMs);
    }

    [Fact]
    public void SshMarksFailedWhenNoBannerArrived()
    {
        var results = new[]
        {
            new IpProbeResult("ssh.github.com", IPAddress.Parse("20.205.243.160"), ProbeState.SshFailed, 40, 0, 40),
        };

        var outcome = SelectionRules.Select(Ssh, results);

        Assert.Equal(ProbeState.SshFailed, outcome.State);
        Assert.Null(outcome.SelectedAddress);
    }

    private static IpProbeResult Ok(string ip, long tcp, long tls) =>
        new("github.com", IPAddress.Parse(ip), ProbeState.Ok, tcp, tls, tcp + tls);
}
