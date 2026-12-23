namespace ZabanLab.Application.Modules.System;

/// <summary>
/// Safe information about this API instance. It is used by GET /api/v1/system/info.
/// </summary>
public sealed record SystemInfoDto(
    string ApplicationName,
    string Version,
    string Environment,
    string Framework,
    string OperatingSystem,
    string DatabaseProvider,
    AiServiceInfo AiService,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset ServerTimeUtc,
    IReadOnlyList<string> SupportedApiVersions,
    string ApiVersion);

public sealed record AiServiceInfo(string BaseUrl, int TimeoutSeconds);
