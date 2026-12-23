using ZabanLab.Application.Common.Messaging;
using ZabanLab.Shared.Contracts;

namespace ZabanLab.Application.Modules.Projects.Activity.GetProjectActivity;

/// <summary>
/// Lists audit entries of one project. Only an administrator can include a deleted project.
/// </summary>
public sealed record GetProjectActivityQuery(
    Guid ProjectId,
    int Page = 1,
    int PageSize = 20,
    bool IncludeDeleted = false) : IQuery<PagedResult<ProjectActivityDto>>;
