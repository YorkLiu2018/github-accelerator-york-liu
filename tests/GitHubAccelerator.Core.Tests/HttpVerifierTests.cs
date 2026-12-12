using System.Net;
using System.Net.Http;
using GitHubAccelerator.Core.Infrastructure;
using GitHubAccelerator.Core.Services;

namespace GitHubAccelerator.Core.Tests;

public class HttpVerifierTests
{
    [Fact]
    public async Task VerifiesAllThreeEndpoints()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var verifier = new HttpVerifier(new HttpClient(handler), NullLogger.Instance);

        var checks = await verifier.VerifyAsync(CancellationToken.None);

        Assert.Equal(3, checks.Count);
        Assert.All(checks, check => Assert.True(check.Success, check.Error));
        Assert.Contains(handler.Requests, uri => uri.Host == "github.com");
        Assert.Contains(handler.Requests, uri => uri.Host == "api.github.com");
        Assert.Contains(handler.Requests, uri => uri.Host == "codeload.github.com");
    }

    [Fact]
    public async Task RecordsHttpFailureWithoutStoppingOtherChecks()
    {
        var handler = new StubHandler(request =>
            request.RequestUri!.Host == "api.github.com"
                ? new HttpResponseMessage(HttpStatusCode.InternalServerError)
                : new HttpResponseMessage(HttpStatusCode.OK));
        var verifier = new HttpVerifier(new HttpClient(handler), NullLogger.Instance);

        var checks = await verifier.VerifyAsync(CancellationToken.None);

        var api = checks.Single(check => check.Url.Contains("api.github.com"));
        Assert.False(api.Success);
        Assert.Equal(500, api.StatusCode);
        Assert.Equal(2, checks.Count(check => check.Success));
    }

    [Fact]
    public async Task RecordsExceptionAsFailureAndContinues()
    {
        var handler = new StubHandler(request =>
            request.RequestUri!.Host == "api.github.com"
                ? throw new HttpRequestException("boom")
                : new HttpResponseMessage(HttpStatusCode.OK));
        var verifier = new HttpVerifier(new HttpClient(handler), NullLogger.Instance);

        var checks = await verifier.VerifyAsync(CancellationToken.None);

        var api = checks.Single(check => check.Url.Contains("api.github.com"));
        Assert.False(api.Success);
        Assert.False(string.IsNullOrWhiteSpace(api.Error));
        Assert.Equal(2, checks.Count(check => check.Success));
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
    }
}
