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
    public async Task LimitsConcurrencyOfDohRequests()
    {
        var current = 0;
        var maximum = 0;
        var gate = new object();
        var handler = new AsyncStubHandler(async (_, ct) =>
        {
            lock (gate)
            {
                current++;
                maximum = Math.Max(maximum, current);
            }

            try
            {
                await Task.Delay(20, ct);
                return StubHandler.Json("140.82.112.3");
            }
            finally
            {
                lock (gate)
                {
                    current--;
                }
            }
        });
        var http = new HttpClient(handler);
        var resolver = new DohIpResolver(http, NullLogger.Instance, Sources);

        var tasks = Enumerable.Range(0, 10)
            .Select(_ => resolver.ResolveAsync(Domain(), includeIpv6: false, CancellationToken.None));
        await Task.WhenAll(tasks);

        Assert.InRange(maximum, 1, 8);
    }

    [Fact]
    public async Task ChecksOptionalSourcesOnceAndSkipsThemWhenUnavailable()
    {
        var handler = new StubHandler(request =>
        {
            if (request.RequestUri!.Host == "opt1.test")
            {
                throw new HttpRequestException("blocked");
            }

            return StubHandler.Json("140.82.112.3");
        });
        var sources = new[]
        {
            new DohSource("s1", "https://s1.test/resolve"),
            new DohSource("opt1", "https://opt1.test/resolve", Optional: true),
        };
        var http = new HttpClient(handler);
        var resolver = new DohIpResolver(http, NullLogger.Instance, sources);

        await resolver.ResolveAsync(Domain(), includeIpv6: false, CancellationToken.None);
        await resolver.ResolveAsync(Domain(), includeIpv6: false, CancellationToken.None);

        Assert.Equal(1, handler.Requests.Count(uri => uri.Host == "opt1.test"));
    }

    [Fact]
    public async Task RetriesRequiredSourceAfterATransientFailure()
    {
        var calls = 0;
        var handler = new StubHandler(request =>
        {
            if (request.RequestUri!.Host == "s1.test")
            {
                calls++;
                if (calls == 1)
                {
                    throw new HttpRequestException("transient");
                }

                return StubHandler.Json("140.82.112.3");
            }

            return StubHandler.Json();
        });
        var sources = new[] { new DohSource("s1", "https://s1.test/resolve") };
        var resolver = new DohIpResolver(new HttpClient(handler), NullLogger.Instance, sources);
        var domain = Domain("20.205.243.166");

        var first = await resolver.ResolveAsync(domain, includeIpv6: false, CancellationToken.None);
        Assert.DoesNotContain(first, ip => ip.ToString() == "140.82.112.3");

        var second = await resolver.ResolveAsync(domain, includeIpv6: false, CancellationToken.None);

        Assert.Contains(second, ip => ip.ToString() == "140.82.112.3");
        Assert.Equal(2, calls);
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

    private sealed class AsyncStubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _responder;

        public AsyncStubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) =>
            _responder = responder;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            _responder(request, cancellationToken);
    }
}
