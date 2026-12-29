using System.IO;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.FileProviders;
using ZabanLab.Infrastructure;
using ZabanLab.Infrastructure.Services;

namespace ZabanLab.UnitTests.Infrastructure;

public sealed class PersianNlpClientRegistrationTests
{
    [Fact]
    public void AddPersianNlpClient_RegistersTypedClientWithExpectedConfiguration()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AiService:BaseUrl"] = "http://ai.test:9000",
                ["AiService:ProcessingTimeoutSeconds"] = "60",
                ["AiService:ConnectTimeoutSeconds"] = "7",
                ["AiService:ApiKey"] = "registration-service-key-0123456789abcdef"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddHttpContextAccessor();
        services.AddLogging();
        services.AddPersianNlpClient(configuration, new TestEnvironment("Development"));

        using var provider = services.BuildServiceProvider();
        var client = provider.GetRequiredService<ZabanLab.Application.Common.Abstractions.IPersianNlpClient>();

        Assert.IsType<PersianNlpClient>(client);
        Assert.Equal(new Uri("http://ai.test:9000/"), ((PersianNlpClient)client).HttpClient.BaseAddress);
        Assert.Equal(Timeout.InfiniteTimeSpan, ((PersianNlpClient)client).HttpClient.Timeout);
    }

    [Fact]
    public void AddPersianNlpClient_AllowsMissingKeyInDevelopment()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AiService:BaseUrl"] = "http://ai.test:9000"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddHttpContextAccessor();
        services.AddLogging();
        services.AddPersianNlpClient(configuration, new TestEnvironment("Development"));

        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetRequiredService<ZabanLab.Application.Common.Abstractions.IPersianNlpClient>());
    }

    [Fact]
    public void AddPersianNlpClient_ThrowsInProductionWhenKeyIsMissing()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AiService:BaseUrl"] = "http://ai.test:9000"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddHttpContextAccessor();
        services.AddLogging();

        var exception = Assert.Throws<InvalidOperationException>(
            () => services.AddPersianNlpClient(configuration, new TestEnvironment("Production")));

        Assert.Contains("AiService__ApiKey", exception.Message);
    }

    [Fact]
    public void AddPersianNlpClient_ThrowsWhenBaseUrlIsInvalid()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AiService:BaseUrl"] = "not-a-url",
                ["AiService:ApiKey"] = "registration-service-key-0123456789abcdef"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddHttpContextAccessor();
        services.AddLogging();

        Assert.Throws<InvalidOperationException>(
            () => services.AddPersianNlpClient(configuration, new TestEnvironment("Production")));
    }

    private sealed class TestEnvironment : IHostEnvironment
    {
        public TestEnvironment(string environmentName)
        {
            EnvironmentName = environmentName;
        }

        public string EnvironmentName { get; set; }

        public string ApplicationName { get; set; } = "Tests";

        public string ContentRootPath { get; set; } = string.Empty;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
