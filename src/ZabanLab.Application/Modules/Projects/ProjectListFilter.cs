using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.Application.Modules.Projects;

/// <summary>
/// Query parameters for a project list. A null <see cref="OwnerId"/> means every project,
/// which is only allowed for administrators and reviewers. When <see cref="MemberUserId"/>
/// is set, projects where that user is a member are included.
/// </summary>
public sealed record ProjectListFilter(
    int Page,
    int PageSize,
    Guid? OwnerId,
    ProjectStatus? Status,
    string? Search,
    string SortBy,
    bool Descending,
    Guid? MemberUserId = null)
{
    public int Skip => (Page - 1) * PageSize;
}
