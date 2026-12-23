using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.Application.Modules.Projects;

/// <summary>
/// Persistence contract for the project aggregate. Implemented with EF Core in Infrastructure.
/// </summary>
public interface IResearchProjectRepository
{
    Task<ResearchProject?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    Task<bool> NameExistsForOwnerAsync(
        string name,
        Guid ownerId,
        Guid? excludeProjectId = null,
        CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<ResearchProject> Items, int TotalCount)> ListAsync(
        ProjectListFilter filter,
        CancellationToken cancellationToken = default);

    Task AddAsync(ResearchProject project, CancellationToken cancellationToken = default);

    Task UpdateAsync(ResearchProject project, CancellationToken cancellationToken = default);

    Task DeleteAsync(ResearchProject project, CancellationToken cancellationToken = default);
}
