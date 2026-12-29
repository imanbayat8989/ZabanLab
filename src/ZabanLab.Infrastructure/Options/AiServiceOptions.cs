namespace ZabanLab.Infrastructure.Options;

/// <summary>
/// Connection settings for the independent Python FastAPI service.
/// </summary>
public sealed class AiServiceOptions
{
    public const string SectionName = "AiService";

    public string BaseUrl { get; set; } = "http://localhost:8000";

    public int TimeoutSeconds { get; set; } = 30;

    public int ProcessingTimeoutSeconds { get; set; } = 60;

    public int HealthTimeoutSeconds { get; set; } = 5;

    public int ConnectTimeoutSeconds { get; set; } = 5;

    public int MaxRetries { get; set; } = 2;

    public int RetryBaseDelayMilliseconds { get; set; } = 100;

    public string ApiKey { get; set; } = string.Empty;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(BaseUrl);
}
