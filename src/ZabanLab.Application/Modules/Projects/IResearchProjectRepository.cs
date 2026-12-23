using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.Application.Modules.Projects;

/// <summary>
/// Persistence contract for the project aggregate. Implemented with EF Core in Infrastructure.
/// </summary>
public interface IResearchProjectRepository
{
    Task<ResearchProject?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads a project even when it is soft deleted. Used only by administrator audit paths.
    /// </summary>
    Task<ResearchProject?> GetByIdIncludingDeletedAsync(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<bool> NameExistsForOwnerAsync(
        string name,
        Guid ownerId,
        Guid? excludeProjectId = null,
        CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<ResearchProject> Items, int TotalCount)> ListAsync(
        ProjectListFilter filter,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists soft-deleted projects for administrator audit.
    /// </summary>
    Task<(IReadOnlyList<ResearchProject> Items, int TotalCount)> ListDeletedAsync(
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task AddAsync(ResearchProject project, CancellationToken cancellationToken = default);

    Task UpdateAsync(ResearchProject project, CancellationToken cancellationToken = default);

    Task DeleteAsync(ResearchProject project, CancellationToken cancellationToken = default);
}
