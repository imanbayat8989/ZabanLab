namespace ZabanLab.Application.Common.Abstractions;

/// <summary>
/// Creates access tokens. Token signing details stay in Infrastructure.
/// </summary>
public interface IJwtTokenService
{
    AccessToken CreateAccessToken(Guid userId, string userName, string? email, IEnumerable<string> roles);
}

/// <summary>
/// A signed bearer token and the moment it expires.
/// </summary>
public sealed record AccessToken(string Token, DateTimeOffset ExpiresAtUtc, string TokenType = "Bearer");
