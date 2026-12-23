using ZabanLab.Domain.Modules.Identity;

namespace ZabanLab.Application.Common.Abstractions;

/// <summary>
/// Persistence of refresh tokens. Only hashes are stored; the raw token never reaches the database.
/// </summary>
public interface IRefreshTokenStore
{
    /// <summary>
    /// Stores a new token and saves immediately.
    /// </summary>
    Task AddAsync(RefreshToken token, CancellationToken cancellationToken);

    Task<RefreshToken?> GetByHashAsync(string tokenHash, CancellationToken cancellationToken);

    /// <summary>
    /// Atomically revokes the token with this hash and stores its replacement in one transaction.
    /// Returns false when the token was already revoked or replaced by a concurrent request,
    /// which means the token was reused.
    /// </summary>
    Task<bool> TryRotateAsync(
        string tokenHash,
        DateTimeOffset revokedAtUtc,
        RefreshToken replacement,
        CancellationToken cancellationToken);

    /// <summary>
    /// Revokes one token of this user. It is idempotent and does nothing when the token is
    /// unknown or belongs to another user.
    /// </summary>
    Task RevokeAsync(string tokenHash, Guid userId, DateTimeOffset revokedAtUtc, CancellationToken cancellationToken);

    /// <summary>
    /// Revokes every active token of a user. Used on logout of all sessions and when reuse is detected.
    /// </summary>
    Task<int> RevokeAllForUserAsync(Guid userId, DateTimeOffset revokedAtUtc, CancellationToken cancellationToken);
}

/// <summary>
/// Creates and hashes refresh tokens. The raw value is returned once, to the client only.
/// </summary>
public interface IRefreshTokenService
{
    RefreshTokenIssue Generate(Guid userId, DateTimeOffset issuedAtUtc, string? createdByIp);

    /// <summary>
    /// Hashes a raw token so it can be compared with the stored hash.
    /// </summary>
    string Hash(string rawToken);
}

/// <summary>
/// A new refresh token: the raw value for the client plus the entity for the database.
/// </summary>
public sealed record RefreshTokenIssue(string RawToken, RefreshToken Token);
