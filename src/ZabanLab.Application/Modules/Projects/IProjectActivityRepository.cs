using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.Application.Modules.Projects;

/// <summary>
/// Persistence contract for project audit entries.
/// </summary>
public interface IProjectActivityRepository
{
    Task AddAsync(ProjectActivity activity, CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<ProjectActivity> Items, int TotalCount)> ListAsync(
        Guid projectId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);
}
