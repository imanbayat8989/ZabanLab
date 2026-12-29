using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.IntegrationTests.TestSupport;

namespace ZabanLab.IntegrationTests;

/// <summary>
/// Real PostgreSQL host with the analysis worker enabled and a deterministic fake NLP client.
/// Used only by analysis integration tests; the shared PostgresApiFactory keeps the worker off.
/// </summary>
public sealed class AnalysisPostgresApiFactory : PostgresApiFactory
{
    public FakeAnalysisWorkerNlpClient Client { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);

        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AnalysisWorker:Enabled"] = "true",
                ["AnalysisWorker:PollIntervalMilliseconds"] = "50",
                ["AnalysisWorker:LeaseSeconds"] = "30",
                ["AnalysisWorker:ChunkSize"] = "2",
                ["AnalysisWorker:WorkerId"] = "integration-worker",
                ["AiService:ProcessingTimeoutSeconds"] = "10"
            });
        });

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IPersianNlpClient>();
            services.AddSingleton<IPersianNlpClient>(Client);
        });
    }
}
