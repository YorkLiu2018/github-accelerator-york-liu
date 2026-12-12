using System.Net;
using System.Net.Http;
using GitHubAccelerator.Core.Dns;
using GitHubAccelerator.Core.Infrastructure;
using GitHubAccelerator.Core.Models;

namespace GitHubAccelerator.Core.Tests;

public class DohIpResolverTests
{
    private static readonly DohSource[] Sources =
    {
        new("s1", "https://s1.test/resolve"),
        new("s2", "https://s2.test/resolve"),
        new("s3", "https://s3.test/resolve"),
    };

    private static DomainSpec Domain(params string[] seeds) =>
        new("github.com", "test", DomainKind.Https, seeds.Length == 0 ? new[] { "20.205.243.166" } : seeds);

    [Fact]
    public async Task MergesSourcesDeduplicatesAndKeepsSeeds()
    {
        var handler = new StubHandler(_ => StubHandler.Json("140.82.112.3", "140.82.113.3"));
        var resolver = CreateResolver(handler, Domain("20.205.243.166"));

        var result = await resolver.ResolveAsync(Domain("20.205.243.166"), includeIpv6: false, CancellationToken.None);

        Assert.Equal(result.Count, result.Distinct().Count());
        Assert.Contains(result, ip => ip.ToString() == "20.205.243.166");
        Assert.Contains(result, ip => ip.ToString() == "140.82.112.3");
        Assert.Equal(3, result.Count);
    }

    [Fact]
    public async Task SkipsAaaaQueriesWhenIpv6Disabled()
    {
        var handler = new StubHandler(_ => StubHandler.Json("140.82.112.3"));
        var resolver = CreateResolver(handler, Domain());

        await resolver.ResolveAsync(Domain(), includeIpv6: false, CancellationToken.None);

        Assert.NotEmpty(handler.Requests);
        Assert.All(handler.Requests, uri => Assert.DoesNotContain("type=AAAA", uri.Query));
    }

    [Fact]
    public async Task FiltersNonPublicAddresses()
    {
        var handler = new StubHandler(_ => StubHandler.Json(
            "0.0.0.0", "127.0.0.1", "192.168.1.10", "10.1.2.3", "224.0.0.1", "8.8.8.8"));
        var resolver = CreateResolver(handler, Domain("20.205.243.166"));

        var result = await resolver.ResolveAsync(Domain("20.205.243.166"), includeIpv6: false, CancellationToken.None);

        Assert.Equal(
            new[] { "20.205.243.166", "8.8.8.8" },
            result.Select(ip => ip.ToString()).OrderBy(s => s));
    }

    [Fact]
    public async Task CapsCandidatesPerAddressFamily()
    {
        var ipv4 = Enumerable.Range(1, 10).Select(i => $"1.1.1.{i}").ToArray();
        var ipv6 = Enumerable.Range(1, 6).Select(i => $"2606:50c0:8000::{i}").ToArray();
        var handler = new StubHandler(request =>
            request.RequestUri!.Query.Contains("type=AAAA")
                ? StubHandler.Json(ipv6)
                : StubHandler.Json(ipv4));
        var resolver = CreateResolver(handler, new DomainSpec("github.com", "test", DomainKind.Https, Array.Empty<string>()));

        var result = await resolver.ResolveAsync(
            new DomainSpec("github.com", "test", DomainKind.Https, Array.Empty<string>()),
            includeIpv6: true,
            CancellationToken.None);

        Assert.Equal(8, result.Count(ip => ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork));
        Assert.Equal(4, result.Count(ip => ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6));
    }

    [Fact]
    public async Task SurvivesASourceThatThrows()
    {
        var handler = new StubHandler(request =>
        {
            if (request.RequestUri!.Host == "s2.test")
            {
                throw new HttpRequestException("boom");
            }

            return StubHandler.Json("140.82.112.3");
        });
        var resolver = CreateResolver(handler, Domain());

        var result = await resolver.ResolveAsync(Domain(), includeIpv6: false, CancellationToken.None);

        Assert.Contains(result, ip => ip.ToString() == "140.82.112.3");
    }

    private static DohIpResolver CreateResolver(HttpMessageHandler handler, DomainSpec domain)
    {
        var http = new HttpClient(handler);
        return new DohIpResolver(http, NullLogger.Instance, Sources);
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) => _responder = responder;

        public List<Uri> Requests { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            return Task.FromResult(_responder(request));
        }

        public static HttpResponseMessage Json(params string[] ips)
        {
            var answers = string.Join(",", ips.Select(ip =>
                $"{{\"name\":\"x.\",\"type\":{(ip.Contains(':') ? 28 : 1)},\"data\":\"{ip}\"}}"));
            var json = $"{{\"Status\":0,\"Answer\":[{answers}]}}";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, System.Text.Encoding.UTF8, "application/dns-json"),
            };
        }
    }
}
