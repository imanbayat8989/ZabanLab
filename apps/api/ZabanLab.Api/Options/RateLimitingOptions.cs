namespace ZabanLab.Api.Options;

/// <summary>
/// Global request budget per client address.
/// </summary>
public sealed class RateLimitingOptions
{
    public const string SectionName = "RateLimiting";

    public int PermitLimit { get; set; } = 120;

    public int WindowSeconds { get; set; } = 60;

    /// <summary>
    /// Stricter budget for login, register and refresh, so password guessing is expensive.
    /// </summary>
    public int AuthPermitLimit { get; set; } = 10;

    public int AuthWindowSeconds { get; set; } = 60;
}

/// <summary>
/// Browser origins that may call the API. Empty means no cross-origin access.
/// </summary>
public sealed class CorsOptions
{
    public const string SectionName = "Cors";

    public string[] AllowedOrigins { get; set; } = [];
}
