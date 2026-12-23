using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.Application.Modules.Projects;

/// <summary>
/// Persistence contract for project memberships.
/// </summary>
public interface IProjectMemberRepository
{
    Task<IReadOnlyList<ProjectMember>> ListByProjectAsync(
        Guid projectId,
        CancellationToken cancellationToken = default);

    Task<ProjectMember?> GetAsync(
        Guid projectId,
        Guid userId,
        CancellationToken cancellationToken = default);

    Task AddAsync(ProjectMember member, CancellationToken cancellationToken = default);

    Task UpdateAsync(ProjectMember member, CancellationToken cancellationToken = default);

    Task RemoveAsync(ProjectMember member, CancellationToken cancellationToken = default);
}
