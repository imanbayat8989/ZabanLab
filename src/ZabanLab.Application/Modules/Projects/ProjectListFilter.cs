using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.Application.Modules.Projects;

/// <summary>
/// Query parameters for a project list. A null <see cref="OwnerId"/> means every project,
/// which is only allowed for administrators and reviewers.
/// </summary>
public sealed record ProjectListFilter(
    int Page,
    int PageSize,
    Guid? OwnerId,
    ProjectStatus? Status,
    string? Search,
    string SortBy,
    bool Descending)
{
    public int Skip => (Page - 1) * PageSize;
}
