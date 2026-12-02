using LinkBalaa.Web.Domain;
using Microsoft.AspNetCore.RateLimiting;

namespace LinkBalaa.Web.Api;

public sealed record CheckRequest(string? Url);

public sealed record CheckResponse(
    string Input,
    string Verdict,
    string? FinalUrl,
    string? Reason,
    DateTimeOffset CheckedAt,
    bool Cached);

public static class CheckEndpoint
{
    public static IEndpointRouteBuilder MapCheckEndpoint(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v1/check", async (
                CheckRequest request,
                LinkChecker checker,
                CancellationToken cancellationToken) =>
            {
                if (string.IsNullOrWhiteSpace(request?.Url))
                {
                    return Results.BadRequest(new { error = Reasons.InvalidUrl });
                }

                var result = await checker.CheckAsync(request.Url, cancellationToken);

                if (result.Reason == Reasons.InvalidUrl)
                {
                    return Results.BadRequest(new { error = Reasons.InvalidUrl });
                }

                return Results.Ok(new CheckResponse(
                    result.Input,
                    CheckResult.VerdictText(result.Verdict),
                    result.FinalUrl,
                    result.Reason,
                    result.CheckedAt,
                    result.Cached));
            })
            .RequireRateLimiting("check")
            .WithName("check");

        return app;
    }
}
