namespace ZabanLab.Domain.Common;

/// <summary>
/// Entity that keeps track of who created or changed it and when.
/// The persistence layer fills these values; domain code never sets them.
/// </summary>
public abstract class AuditableEntity : Entity
{
    protected AuditableEntity()
    {
    }

    protected AuditableEntity(Guid id)
        : base(id)
    {
    }

    public DateTimeOffset CreatedAtUtc { get; private set; }

    public string? CreatedBy { get; private set; }

    public DateTimeOffset? UpdatedAtUtc { get; private set; }

    public string? UpdatedBy { get; private set; }

    /// <summary>
    /// Set by the persistence layer when the entity is first stored.
    /// </summary>
    public void ApplyCreationStamp(DateTimeOffset at, string? by)
    {
        CreatedAtUtc = at;
        CreatedBy = by;
    }

    /// <summary>
    /// Set by the persistence layer when the entity changes.
    /// </summary>
    public void ApplyModificationStamp(DateTimeOffset at, string? by)
    {
        UpdatedAtUtc = at;
        UpdatedBy = by;
    }
}
