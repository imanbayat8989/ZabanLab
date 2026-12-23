namespace ZabanLab.Application.Common.Models.System;

/// <summary>
/// Runtime facts about this API instance. Never contains connection strings or keys.
/// </summary>
public sealed record SystemRuntimeInfo(
    string ApplicationName,
    string Version,
    string EnvironmentName,
    string Framework,
    string OperatingSystem,
    string DatabaseProvider,
    string AiServiceBaseUrl,
    int AiServiceTimeoutSeconds,
    DateTimeOffset StartedAtUtc,
    IReadOnlyList<string> SupportedApiVersions);
