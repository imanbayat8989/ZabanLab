using Microsoft.Extensions.DependencyInjection;
using ZabanLab.Application;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Application.Modules.Projects.CreateProject;
using ZabanLab.Application.Modules.System;

namespace ZabanLab.UnitTests.Application;

public sealed class MediatorTests
{
    [Fact]
    public async Task SendAsync_DispatchesToHandler()
    {
        await using var provider = BuildProvider();
        using var scope = provider.CreateScope();
        var sender = scope.ServiceProvider.GetRequiredService<ISender>();

        var dto = await sender.SendAsync(new CreateProjectCommand("Sent through mediator", null));

        Assert.Equal("Sent through mediator", dto.Name);
    }

    [Fact]
    public async Task SendAsync_RunsFluentValidationBeforeTheHandler()
    {
        await using var provider = BuildProvider();
        using var scope = provider.CreateScope();
        var sender = scope.ServiceProvider.GetRequiredService<ISender>();

        var exception = await Assert.ThrowsAsync<RequestValidationException>(() =>
            sender.SendAsync(new CreateProjectCommand(string.Empty, null)));

        Assert.Contains("Name", exception.Errors.Keys);
    }

    [Fact]
    public async Task SendAsync_RunsQueryHandler()
    {
        await using var provider = BuildProvider();
        using var scope = provider.CreateScope();
        var sender = scope.ServiceProvider.GetRequiredService<ISender>();

        var systemInfo = await sender.SendAsync(new GetSystemInfoQuery());

        Assert.Equal("ZabanLab API (test)", systemInfo.ApplicationName);
        Assert.Equal("v1", systemInfo.ApiVersion);
    }

    private static ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();

        services.AddLogging();
        services.AddApplication();

        services.AddScoped<ICurrentUser>(_ => new TestDoubles.FakeCurrentUser());
        services.AddScoped<IResearchProjectRepository, TestDoubles.InMemoryResearchProjectRepository>();
        services.AddScoped<IProjectMemberRepository, TestDoubles.InMemoryProjectMemberRepository>();
        services.AddScoped<IProjectReviewRepository, TestDoubles.InMemoryProjectReviewRepository>();
        services.AddScoped<IProjectActivityRepository, TestDoubles.InMemoryProjectActivityRepository>();
        services.AddScoped<IProjectWorkflowExecutor, TestDoubles.InMemoryProjectWorkflowExecutor>();
        services.AddSingleton<IDateTimeProvider>(TestDoubles.FixedClock.Default);
        services.AddSingleton<ISystemInfoProvider>(new FakeSystemInfoProvider());

        return services.BuildServiceProvider();
    }

    private sealed class FakeSystemInfoProvider : ISystemInfoProvider
    {
        public ZabanLab.Application.Common.Models.System.SystemRuntimeInfo GetRuntimeInfo() =>
            new(
                ApplicationName: "ZabanLab API (test)",
                Version: "1.0.0-test",
                EnvironmentName: "Testing",
                Framework: ".NET 10.0",
                OperatingSystem: "Test OS",
                DatabaseProvider: "InMemory",
                AiServiceBaseUrl: "http://localhost:8000",
                AiServiceTimeoutSeconds: 30,
                StartedAtUtc: DateTimeOffset.UnixEpoch,
                SupportedApiVersions: ["v1"]);
    }
}
