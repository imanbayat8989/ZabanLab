using ZabanLab.Domain.Common;

namespace ZabanLab.Domain.Modules.Projects;

/// <summary>
/// Immutable audit entry for one project action.
/// </summary>
public sealed class ProjectActivity : Entity
{
    public const int SummaryMaxLength = 500;

    private ProjectActivity()
    {
    }

    private ProjectActivity(
        Guid projectId,
        Guid? actorUserId,
        ProjectActivityType type,
        string summary,
        DateTimeOffset createdAtUtc)
    {
        ProjectId = projectId;
        ActorUserId = actorUserId;
        Type = type;
        Summary = summary;
        CreatedAtUtc = createdAtUtc;
    }

    public Guid ProjectId { get; private set; }

    public Guid? ActorUserId { get; private set; }

    public ProjectActivityType Type { get; private set; }

    public string Summary { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAtUtc { get; private set; }

    public static ProjectActivity Create(
        Guid projectId,
        Guid? actorUserId,
        ProjectActivityType type,
        string summary,
        DateTimeOffset createdAtUtc)
    {
        if (projectId == Guid.Empty)
        {
            throw new DomainValidationException("An activity must belong to a project.");
        }

        if (!Enum.IsDefined(type))
        {
            throw new DomainValidationException("Unknown project activity type.");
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

        return new ProjectActivity(
            projectId,
            actorUserId == Guid.Empty ? null : actorUserId,
            type,
            trimmed,
            createdAtUtc);
    }
}
