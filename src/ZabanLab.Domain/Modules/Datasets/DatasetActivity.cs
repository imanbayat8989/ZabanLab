using ZabanLab.Domain.Common;

namespace ZabanLab.Domain.Modules.Datasets;

/// <summary>
/// Immutable audit entry for one dataset action. Summaries never contain corpus text or secrets.
/// </summary>
public sealed class DatasetActivity : Entity
{
    public const int SummaryMaxLength = 500;

    private DatasetActivity()
    {
    }

    private DatasetActivity(
        Guid datasetId,
        Guid? actorUserId,
        DatasetActivityType type,
        string summary,
        DateTimeOffset createdAtUtc)
    {
        DatasetId = datasetId;
        ActorUserId = actorUserId;
        Type = type;
        Summary = summary;
        CreatedAtUtc = createdAtUtc;
    }

    public Guid DatasetId { get; private set; }

    public Guid? ActorUserId { get; private set; }

    public DatasetActivityType Type { get; private set; }

    public string Summary { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAtUtc { get; private set; }

    public static DatasetActivity Create(
        Guid datasetId,
        Guid? actorUserId,
        DatasetActivityType type,
        string summary,
        DateTimeOffset createdAtUtc)
    {
        if (datasetId == Guid.Empty)
        {
            throw new DomainValidationException("An activity must belong to a dataset.");
        }

        if (!Enum.IsDefined(type))
        {
            throw new DomainValidationException("Unknown dataset activity type.");
        }

        var trimmed = summary?.Trim() ?? string.Empty;

        if (trimmed.Length == 0)
        {
            throw new DomainValidationException("An activity summary is required.");
        }

        if (trimmed.Length > SummaryMaxLength)
        {
            throw new DomainValidationException(
                $"An activity summary cannot be longer than {SummaryMaxLength} characters.");
        }

        return new DatasetActivity(
            datasetId,
            actorUserId == Guid.Empty ? null : actorUserId,
            type,
            trimmed,
            createdAtUtc);
    }
}
