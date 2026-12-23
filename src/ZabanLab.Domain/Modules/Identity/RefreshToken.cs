using ZabanLab.Domain.Common;

namespace ZabanLab.Domain.Modules.Identity;

/// <summary>
/// A long-lived session token. Only a SHA-256 hash of the raw token is stored, so a
/// database leak does not expose usable tokens.
/// </summary>
public sealed class RefreshToken : Entity
{
    public const int HashLength = 64;

    private RefreshToken()
    {
    }

    private RefreshToken(
        Guid userId,
        string tokenHash,
        DateTimeOffset issuedAtUtc,
        DateTimeOffset expiresAtUtc,
        string? createdByIp)
    {
        UserId = userId;
        TokenHash = tokenHash;
        CreatedAtUtc = issuedAtUtc;
        ExpiresAtUtc = expiresAtUtc;
        CreatedByIp = createdByIp;
    }

    public Guid UserId { get; private set; }

    /// <summary>
    /// Lower-case hexadecimal SHA-256 of the raw token. The raw value is never stored.
    /// </summary>
    public string TokenHash { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAtUtc { get; private set; }

    public DateTimeOffset ExpiresAtUtc { get; private set; }

    public DateTimeOffset? RevokedAtUtc { get; private set; }

    /// <summary>
    /// Hash of the token that replaced this one during rotation. Used to follow a token family.
    /// </summary>
    public string? ReplacedByTokenHash { get; private set; }

    public string? CreatedByIp { get; private set; }

    public bool IsRevoked => RevokedAtUtc is not null;

    public bool IsExpired(DateTimeOffset now) => now >= ExpiresAtUtc;

    public bool IsActive(DateTimeOffset now) => !IsRevoked && !IsExpired(now);

    public static RefreshToken Issue(
        Guid userId,
        string tokenHash,
        DateTimeOffset issuedAtUtc,
        TimeSpan lifetime,
        string? createdByIp = null)
    {
        if (userId == Guid.Empty)
        {
            throw new DomainValidationException("A refresh token must belong to a user.");
        }

        if (string.IsNullOrWhiteSpace(tokenHash) || tokenHash.Length != HashLength)
        {
            throw new DomainValidationException($"A refresh token hash must have {HashLength} characters.");
        }

        if (lifetime <= TimeSpan.Zero)
        {
            throw new DomainValidationException("A refresh token lifetime must be positive.");
        }

        return new RefreshToken(userId, tokenHash, issuedAtUtc, issuedAtUtc.Add(lifetime), createdByIp);
    }

    /// <summary>
    /// Marks the token as no longer usable. Revocation is idempotent: the first timestamp wins.
    /// </summary>
    public void Revoke(DateTimeOffset atUtc, string? replacedByTokenHash = null)
    {
        if (IsRevoked)
        {
            return;
        }

        RevokedAtUtc = atUtc;
        ReplacedByTokenHash = replacedByTokenHash;
    }
}
