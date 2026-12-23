using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.Application.Modules.Projects;

/// <summary>
/// Public shape of one project audit entry.
/// </summary>
public sealed record ProjectActivityDto(
    Guid Id,
    Guid ProjectId,
    Guid? ActorUserId,
    string Type,
    string Summary,
    DateTimeOffset CreatedAtUtc);

internal static class ProjectActivityMappings
{
    public static ProjectActivityDto ToDto(this ProjectActivity activity) =>
        new(
            activity.Id,
            activity.ProjectId,
            activity.ActorUserId,
            activity.Type.ToString(),
            activity.Summary,
            activity.CreatedAtUtc);
}
