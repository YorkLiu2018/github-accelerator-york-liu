using System.Diagnostics;
using System.Net.Http;
using GitHubAccelerator.Core.Infrastructure;

namespace GitHubAccelerator.Core.Services;

public sealed class HttpVerifier : IHttpVerifier
{
    private static readonly string[] Urls =
    {
        "https://github.com/robots.txt",
        "https://api.github.com/zen",
        "https://codeload.github.com/github/gitignore/zip/refs/heads/main",
    };

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private readonly HttpClient _http;
    private readonly IAppLogger _logger;

    public HttpVerifier(HttpClient http, IAppLogger logger)
    {
        _http = http;
        _logger = logger;
    }

    public async Task<IReadOnlyList<VerifyCheck>> VerifyAsync(CancellationToken ct)
    {
        var tasks = Urls.Select(url => CheckAsync(url, ct)).ToArray();
        return await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    private async Task<VerifyCheck> CheckAsync(string url, CancellationToken ct)
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(Timeout);
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.UserAgent.ParseAdd("GitHubAccelerator/1.0");

            using var response = await _http
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);

            return new VerifyCheck(
                url,
                response.IsSuccessStatusCode,
                (int)response.StatusCode,
                stopwatch.ElapsedMilliseconds,
                null);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            _logger.Warn($"验证超时: {url}");
            return new VerifyCheck(url, false, null, stopwatch.ElapsedMilliseconds, "超时");
        }
        catch (HttpRequestException ex)
        {
            _logger.Warn($"验证失败: {url} - {ex.Message}");
            return new VerifyCheck(url, false, null, stopwatch.ElapsedMilliseconds, ex.Message);
        }
    }
}
