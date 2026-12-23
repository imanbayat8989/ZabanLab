using System.Reflection;
using Microsoft.Extensions.Options;
using ZabanLab.Api.Configuration;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Models.System;
using ZabanLab.Infrastructure.Options;

namespace ZabanLab.Api.Services;

/// <summary>
/// Reports host facts for GET /api/v1/system/info. It reads no secrets.
/// </summary>
public sealed class SystemInfoProvider : ISystemInfoProvider
{
    private static readonly DateTimeOffset StartedAtUtc = DateTimeOffset.UtcNow;

    private readonly IHostEnvironment _environment;
    private readonly IConfiguration _configuration;
    private readonly AiServiceOptions _aiServiceOptions;
    private readonly DatabaseOptions _databaseOptions;

    public SystemInfoProvider(
        IHostEnvironment environment,
        IConfiguration configuration,
        IOptions<AiServiceOptions> aiServiceOptions,
        IOptions<DatabaseOptions> databaseOptions)
    {
        _environment = environment;
        _configuration = configuration;
        _aiServiceOptions = aiServiceOptions.Value;
        _databaseOptions = databaseOptions.Value;
    }

    public SystemRuntimeInfo GetRuntimeInfo()
    {
        var assembly = Assembly.GetExecutingAssembly();
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString()
            ?? "0.0.0";

        return new SystemRuntimeInfo(
            ApplicationName: _configuration["Application:Name"] ?? "ZabanLab API",
            Version: version,
            EnvironmentName: _environment.EnvironmentName,
            Framework: System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
            OperatingSystem: System.Runtime.InteropServices.RuntimeInformation.OSDescription,
            DatabaseProvider: "PostgreSQL (Npgsql)",
            AiServiceBaseUrl: _aiServiceOptions.BaseUrl,
            AiServiceTimeoutSeconds: _aiServiceOptions.TimeoutSeconds,
            StartedAtUtc: StartedAtUtc,
            SupportedApiVersions: ApiVersions.All);
    }
}
