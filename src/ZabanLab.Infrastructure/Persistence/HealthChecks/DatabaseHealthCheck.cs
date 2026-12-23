using Microsoft.Extensions.Diagnostics.HealthChecks;
using ZabanLab.Infrastructure.Persistence;

namespace ZabanLab.Infrastructure.Persistence.HealthChecks;

/// <summary>
/// Readiness check for PostgreSQL. It gives up after a few seconds, so a load balancer
/// gets an answer while the database is unreachable.
/// </summary>
public sealed class DatabaseHealthCheck : IHealthCheck
{
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(3);

    private readonly ZabanLabDbContext _dbContext;

    public DatabaseHealthCheck(ZabanLabDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        using var timeoutTokenSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutTokenSource.CancelAfter(ProbeTimeout);

        try
        {
            var canConnect = await _dbContext.Database.CanConnectAsync(timeoutTokenSource.Token);

            return canConnect
                ? HealthCheckResult.Healthy("PostgreSQL accepts connections.")
                : HealthCheckResult.Unhealthy("PostgreSQL does not accept connections.");
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return HealthCheckResult.Unhealthy($"PostgreSQL readiness probe failed: {exception.GetType().Name}.");
        }
    }
}
