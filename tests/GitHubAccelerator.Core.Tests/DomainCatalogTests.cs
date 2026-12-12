using System.Net;
using System.Net.Sockets;
using GitHubAccelerator.Core;
using GitHubAccelerator.Core.Models;

namespace GitHubAccelerator.Core.Tests;

public class DomainCatalogTests
{
    private static readonly string[] ExpectedHosts =
    {
        "github.com",
        "api.github.com",
        "codeload.github.com",
        "github.githubassets.com",
        "avatars.githubusercontent.com",
        "camo.githubusercontent.com",
        "media.githubusercontent.com",
        "user-images.githubusercontent.com",
        "objects.githubusercontent.com",
        "pkg-containers.githubusercontent.com",
        "raw.githubusercontent.com",
        "gist.github.com",
        "gist.githubusercontent.com",
        "ghcr.io",
        "ssh.github.com",
    };

    [Fact]
    public void ContainsExactlyTheFifteenExpectedDomains()
    {
        Assert.Equal(15, DomainCatalog.All.Count);
        Assert.Equal(
            ExpectedHosts.OrderBy(h => h, StringComparer.OrdinalIgnoreCase),
            DomainCatalog.All.Select(d => d.Host).OrderBy(h => h, StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public void HostsAreUniqueAndWellFormed()
    {
        Assert.Equal(15, DomainCatalog.All.Select(d => d.Host).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(DomainCatalog.All, d => Assert.NotEqual(UriHostNameType.Unknown, Uri.CheckHostName(d.Host)));
    }

    [Fact]
    public void OnlySshGithubComUsesTheSshKind()
    {
        Assert.Equal(1, DomainCatalog.All.Count(d => d.Kind == DomainKind.Ssh));
        Assert.Equal("ssh.github.com", DomainCatalog.All.Single(d => d.Kind == DomainKind.Ssh).Host);
    }

    [Fact]
    public void SeedIpsParseAndArePublic()
    {
        Assert.All(DomainCatalog.All, domain =>
        {
            Assert.NotEmpty(domain.SeedIps);
            foreach (var seed in domain.SeedIps)
            {
                Assert.True(IPAddress.TryParse(seed, out var ip), $"{domain.Host}: invalid seed '{seed}'");
                Assert.False(IsPrivateOrReserved(ip!), $"{domain.Host}: non-public seed '{seed}'");
            }
        });
    }

    private static bool IsPrivateOrReserved(IPAddress ip)
    {
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            return b[0] is 0 or 10 or 127
                || (b[0] == 169 && b[1] == 254)
                || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                || (b[0] == 192 && b[1] == 168)
                || b[0] >= 224;
        }

        var bytes = ip.GetAddressBytes();
        return IPAddress.IsLoopback(ip)
            || ip.IsIPv6LinkLocal
            || ip.IsIPv6Multicast
            || (bytes[0] & 0xFE) == 0xFC;
    }
}
