using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.Application.Modules.Projects;

/// <summary>
/// Public shape of a project. Database entities never leave the API boundary.
/// </summary>
public sealed record ProjectDto(
    Guid Id,
    string Name,
    string? Description,
    string? Objectives,
    string? Methodology,
    Guid OwnerId,
    string Status,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? UpdatedAtUtc);

internal static class ProjectMappings
{
    public static ProjectDto ToDto(this ResearchProject project) =>
        new(
            project.Id,
            project.Name,
            project.Description,
            project.Objectives,
            project.Methodology,
            project.OwnerId,
            project.Status.ToString(),
            project.CreatedAtUtc,
            project.UpdatedAtUtc);
}
