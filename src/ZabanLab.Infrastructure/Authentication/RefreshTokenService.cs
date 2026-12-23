using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Domain.Modules.Identity;
using ZabanLab.Infrastructure.Options;

namespace ZabanLab.Infrastructure.Authentication;

/// <summary>
/// Creates cryptographically random refresh tokens and hashes them with SHA-256.
/// The raw token is returned to the caller once and is never stored.
/// </summary>
public sealed class RefreshTokenService : IRefreshTokenService
{
    private const int TokenByteLength = 64;

    private readonly JwtOptions _options;

    public RefreshTokenService(IOptions<JwtOptions> options)
    {
        _options = options.Value;
    }

    public RefreshTokenIssue Generate(Guid userId, DateTimeOffset issuedAtUtc, string? createdByIp)
    {
        var rawToken = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(TokenByteLength));

        var lifetime = TimeSpan.FromDays(Math.Max(1, _options.RefreshTokenLifetimeDays));

        var token = RefreshToken.Issue(userId, Hash(rawToken), issuedAtUtc, lifetime, createdByIp);

        return new RefreshTokenIssue(rawToken, token);
    }

    public string Hash(string rawToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rawToken);

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawToken)))
            .ToLowerInvariant();
    }
}
