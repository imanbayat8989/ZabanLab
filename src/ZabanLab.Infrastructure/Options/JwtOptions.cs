namespace ZabanLab.Infrastructure.Options;

/// <summary>
/// JWT settings. The signing key must come from configuration, user secrets or an
/// environment variable named Jwt__SigningKey. It is never committed.
/// </summary>
public sealed class JwtOptions
{
    public const string SectionName = "Jwt";
    public const int MinimumSigningKeyLength = 32;

    public string Issuer { get; set; } = "ZabanLab";

    public string Audience { get; set; } = "ZabanLab.Clients";

    public string SigningKey { get; set; } = string.Empty;

    public int AccessTokenLifetimeMinutes { get; set; } = 60;

    public int ClockSkewSeconds { get; set; } = 30;

    /// <summary>
    /// Lifetime of a refresh token. It is longer than the access token, so a client can
    /// rotate the pair without asking the user for the password.
    /// </summary>
    public int RefreshTokenLifetimeDays { get; set; } = 14;
}
