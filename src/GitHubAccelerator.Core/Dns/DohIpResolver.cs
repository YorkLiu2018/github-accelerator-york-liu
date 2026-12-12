using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using GitHubAccelerator.Core.Infrastructure;
using GitHubAccelerator.Core.Models;

namespace GitHubAccelerator.Core.Dns;

public sealed class DohIpResolver : IIpResolver
{
    private const int MaxIpv4 = 8;
    private const int MaxIpv6 = 4;
    private static readonly TimeSpan QueryTimeout = TimeSpan.FromSeconds(3);

    public static IReadOnlyList<DohSource> DefaultSources { get; } = new[]
    {
        new DohSource("alidns", "https://dns.alidns.com/resolve"),
        new DohSource("dnspod", "https://doh.pub/dns-query"),
        new DohSource("360", "https://doh.360.cn/query"),
        new DohSource("cloudflare", "https://cloudflare-dns.com/dns-query"),
        new DohSource("google", "https://dns.google/resolve"),
    };

    private readonly HttpClient _http;
    private readonly IAppLogger _logger;
    private readonly IReadOnlyList<DohSource> _sources;
    private readonly ConcurrentDictionary<string, byte> _failedSources = new(StringComparer.OrdinalIgnoreCase);

    public DohIpResolver(HttpClient http, IAppLogger logger, IReadOnlyList<DohSource>? sources = null)
    {
        _http = http;
        _logger = logger;
        _sources = sources ?? DefaultSources;
    }

    public async Task<IReadOnlyList<IPAddress>> ResolveAsync(DomainSpec domain, bool includeIpv6, CancellationToken ct)
    {
        var queries = new List<Task<IReadOnlyList<IPAddress>>>();
        foreach (var source in _sources)
        {
            if (_failedSources.ContainsKey(source.Name))
            {
                continue;
            }

            queries.Add(QuerySourceAsync(source, domain.Host, "A", ct));
            if (includeIpv6)
            {
                queries.Add(QuerySourceAsync(source, domain.Host, "AAAA", ct));
            }
        }

        var perSource = await Task.WhenAll(queries).ConfigureAwait(false);

        var candidates = new List<IPAddress>();
        foreach (var seed in domain.SeedIps)
        {
            if (IPAddress.TryParse(seed, out var ip) && IpAddressFilter.IsPublic(ip))
            {
                candidates.Add(ip);
            }
        }

        foreach (var list in perSource)
        {
            candidates.AddRange(list.Where(IpAddressFilter.IsPublic));
        }

        var distinct = candidates.Distinct().ToList();
        var ipv4 = distinct.Where(ip => ip.AddressFamily == AddressFamily.InterNetwork).Take(MaxIpv4);
        var ipv6 = distinct.Where(ip => ip.AddressFamily == AddressFamily.InterNetworkV6).Take(MaxIpv6);
        return ipv4.Concat(ipv6).ToList();
    }

    private async Task<IReadOnlyList<IPAddress>> QuerySourceAsync(
        DohSource source,
        string host,
        string type,
        CancellationToken ct)
    {
        try
        {
            var url = $"{source.BaseUrl}?name={Uri.EscapeDataString(host)}&type={type}";
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Accept.ParseAdd("application/dns-json");

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(QueryTimeout);

            using var response = await _http
                .SendAsync(request, HttpCompletionOption.ResponseContentRead, timeout.Token)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                MarkFailed(source);
                return Array.Empty<IPAddress>();
            }

            var json = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            return DohJsonParser.Parse(json, host);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            MarkFailed(source);
            return Array.Empty<IPAddress>();
        }
        catch (HttpRequestException ex)
        {
            MarkFailed(source);
            _logger.Warn($"DoH {source.Name} 查询失败: {ex.Message}");
            return Array.Empty<IPAddress>();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            MarkFailed(source);
            _logger.Warn($"DoH {source.Name} 异常: {ex.Message}");
            return Array.Empty<IPAddress>();
        }
    }

    private void MarkFailed(DohSource source) => _failedSources.TryAdd(source.Name, 0);
}
