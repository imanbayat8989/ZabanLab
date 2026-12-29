using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ZabanLab.Infrastructure.Options;

namespace ZabanLab.Infrastructure.Services;

/// <summary>
/// In-process hosted worker that polls PostgreSQL for eligible analysis runs.
/// Multiple API or worker processes are safe because claims use FOR UPDATE SKIP LOCKED
/// and leases expire for crash recovery. No message broker is required.
/// </summary>
public sealed class AnalysisRunWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly AnalysisWorkerOptions _options;
    private readonly ILogger<AnalysisRunWorker> _logger;

    public AnalysisRunWorker(
        IServiceScopeFactory scopeFactory,
        IOptions<AnalysisWorkerOptions> options,
        ILogger<AnalysisRunWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            _logger.LogInformation("The analysis worker is disabled by configuration.");
            return;
        }

        var pollDelay = TimeSpan.FromMilliseconds(Math.Max(10, _options.PollIntervalMilliseconds));
        _logger.LogInformation("The analysis worker started.");

        while (!stoppingToken.IsCancellationRequested)
        {
            var processed = false;

            try
            {
                await using var scope = _scopeFactory.CreateAsyncScope();
                var processor = scope.ServiceProvider.GetRequiredService<AnalysisRunProcessor>();
                processed = await processor.ProcessNextAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                _logger.LogError(
                    exception,
                    "An analysis worker iteration failed. The worker retries after the poll interval.");
            }

            if (processed)
            {
                continue;
            }

            try
            {
                await Task.Delay(pollDelay, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
