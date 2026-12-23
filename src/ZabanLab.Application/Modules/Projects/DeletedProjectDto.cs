using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.Application.Modules.Projects;

/// <summary>
/// Audit entry for a soft-deleted project.
/// </summary>
public sealed record DeletedProjectDto(
    Guid Id,
    string Name,
    string? Description,
    Guid OwnerId,
    string Status,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? DeletedAtUtc,
    Guid? DeletedByUserId);

internal static class DeletedProjectMappings
{
    public static DeletedProjectDto ToDeletedDto(this ResearchProject project) =>
        new(
            project.Id,
            project.Name,
            project.Description,
            project.OwnerId,
            project.Status.ToString(),
            project.CreatedAtUtc,
            project.DeletedAtUtc,
            project.DeletedByUserId);
}
