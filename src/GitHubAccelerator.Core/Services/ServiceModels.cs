using GitHubAccelerator.Core.Models;

namespace GitHubAccelerator.Core.Services;

public sealed record AccelerationProgress(int Completed, int Total, string Stage);

public sealed record VerifyCheck(string Url, bool Success, int? StatusCode, long ElapsedMs, string? Error);

public sealed record AccelerationResult(
    bool Succeeded,
    bool PartiallySucceeded,
    IReadOnlyList<DomainProbeOutcome> Outcomes,
    IReadOnlyList<VerifyCheck>? Verification,
    string? Error);

public interface IDnsFlushService
{
    Task<bool> FlushAsync(CancellationToken ct);
}

public interface IHttpVerifier
{
    Task<IReadOnlyList<VerifyCheck>> VerifyAsync(CancellationToken ct);
}
