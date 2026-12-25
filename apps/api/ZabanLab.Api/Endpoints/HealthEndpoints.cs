using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using ZabanLab.Api.Configuration;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Models.Ai;

namespace ZabanLab.Api.Endpoints;

/// <summary>
/// Liveness and readiness probes. Liveness needs no database, so it answers while
/// PostgreSQL is down. Readiness checks the database.
/// </summary>
public static class HealthEndpoints
{
    public static RouteGroupBuilder MapHealthEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/health", (ISystemInfoProvider systemInfo, IDateTimeProvider clock) =>
            {
                var runtime = systemInfo.GetRuntimeInfo();

                return Results.Ok(new HealthResponse(
                    Status: "Healthy",
                    Application: runtime.ApplicationName,
                    Version: runtime.Version,
                    ApiVersion: ApiVersions.Current,
                    TimestampUtc: clock.UtcNow));
            })
            .WithTags("Health")
            .WithName("GetHealth")
            .WithSummary("Liveness probe of the API process.")
            .WithDescription("Returns 200 while the process can serve requests. It does not touch the database.")
            .Produces<HealthResponse>(StatusCodes.Status200OK)
            .AllowAnonymous();

        group.MapGet("/health/ready", async (HealthCheckService healthChecks, CancellationToken cancellationToken) =>
            {
                var report = await healthChecks.CheckHealthAsync(
                    registration => registration.Tags.Contains("ready"),
                    cancellationToken);

                var payload = new ReadinessResponse(
                    Status: report.Status.ToString(),
                    TotalDurationMs: (long)report.TotalDuration.TotalMilliseconds,
                    Checks: report.Entries.ToDictionary(
                        entry => entry.Key,
                        entry => new HealthCheckEntry(
                            entry.Value.Status.ToString(),
                            entry.Value.Description,
                            (long)entry.Value.Duration.TotalMilliseconds)));

                return report.Status == HealthStatus.Healthy
                    ? Results.Ok(payload)
                    : Results.Json(payload, statusCode: StatusCodes.Status503ServiceUnavailable);
            })
            .WithTags("Health")
            .WithName("GetReadiness")
            .WithSummary("Readiness probe including the database.")
            .WithDescription("Returns 200 when every readiness check passes, otherwise 503.")
            .Produces<ReadinessResponse>(StatusCodes.Status200OK)
            .Produces<ReadinessResponse>(StatusCodes.Status503ServiceUnavailable)
            .AllowAnonymous();

        group.MapGet("/health/ai", async (
                IPersianNlpClient nlpClient,
                CancellationToken cancellationToken) =>
            {
                var health = await nlpClient.CheckHealthAsync(cancellationToken);

                var payload = new AiHealthResponse(
                    Available: health.IsAvailable,
                    ServiceVersion: health.ServiceVersion,
                    PipelineVersion: health.PipelineVersion,
                    LatencyMs: (long)(health.Latency?.TotalMilliseconds ?? 0));

                return health.IsAvailable
                    ? Results.Ok(payload)
                    : Results.Json(payload, statusCode: StatusCodes.Status503ServiceUnavailable);
            })
            .WithTags("Health")
            .WithName("GetAiHealth")
            .WithSummary("Health of the Python AI service.")
            .WithDescription(
                "Calls the AI service readiness probe with a short bounded timeout. Returns 200 " +
                "when the service is available and 503 otherwise. It exposes no API keys, base URLs " +
                "or infrastructure details.")
            .Produces<AiHealthResponse>(StatusCodes.Status200OK)
            .Produces<AiHealthResponse>(StatusCodes.Status503ServiceUnavailable)
            .AllowAnonymous();

        return group;
    }
}

public sealed record AiHealthResponse(
    bool Available,
    string? ServiceVersion,
    string? PipelineVersion,
    long LatencyMs);

public sealed record HealthResponse(
    string Status,
    string Application,
    string Version,
    string ApiVersion,
    DateTimeOffset TimestampUtc);

public sealed record ReadinessResponse(
    string Status,
    long TotalDurationMs,
    IReadOnlyDictionary<string, HealthCheckEntry> Checks);

public sealed record HealthCheckEntry(string Status, string? Description, long DurationMs);
