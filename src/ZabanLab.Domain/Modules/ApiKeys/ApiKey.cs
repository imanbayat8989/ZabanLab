using ZabanLab.Domain.Common;

namespace ZabanLab.Domain.Modules.ApiKeys;

/// <summary>
/// API key for machine access. Only a hash is stored, never the plain secret.
/// </summary>
public sealed class ApiKey : AuditableEntity
{
    public const int NameMaxLength = 100;
    public const int PrefixLength = 12;

    private ApiKey()
    {
    }

    private ApiKey(Guid ownerId, string name, string prefix, string hashedKey, DateTimeOffset? expiresAtUtc)
    {
        OwnerId = ownerId;
        Name = name;
        Prefix = prefix;
        HashedKey = hashedKey;
        ExpiresAtUtc = expiresAtUtc;
    }

    public Guid OwnerId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public string Prefix { get; private set; } = string.Empty;

    public string HashedKey { get; private set; } = string.Empty;

    public DateTimeOffset? ExpiresAtUtc { get; private set; }

    public DateTimeOffset? LastUsedAtUtc { get; private set; }

    public DateTimeOffset? RevokedAtUtc { get; private set; }

    public bool IsRevoked => RevokedAtUtc is not null;

    public static ApiKey Issue(
        Guid ownerId,
        string name,
        string prefix,
        string hashedKey,
        DateTimeOffset? expiresAtUtc = null)
    {
        if (ownerId == Guid.Empty)
        {
            throw new DomainValidationException("An API key must have an owner.");
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            throw new DomainValidationException("An API key name is required.");
        }

        if (name.Trim().Length > NameMaxLength)
        {
            throw new DomainValidationException($"An API key name cannot be longer than {NameMaxLength} characters.");
        }

        if (string.IsNullOrWhiteSpace(prefix) || prefix.Length < 6)
        {
            throw new DomainValidationException("An API key prefix must have at least 6 characters.");
        }

        if (string.IsNullOrWhiteSpace(hashedKey))
        {
            throw new DomainValidationException("An API key hash is required.");
        }

        return new ApiKey(ownerId, name.Trim(), prefix.Trim(), hashedKey, expiresAtUtc);
    }

    public bool IsActiveAt(DateTimeOffset now) =>
        !IsRevoked && (ExpiresAtUtc is null || ExpiresAtUtc > now);

    public void MarkUsed(DateTimeOffset at) => LastUsedAtUtc = at;

    public void Revoke(DateTimeOffset at)
    {
        if (IsRevoked)
        {
            return;
        }

        RevokedAtUtc = at;
    }
}
