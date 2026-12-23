using ZabanLab.Application.Common.Messaging;
using ZabanLab.Shared.Contracts;

namespace ZabanLab.Application.Modules.Projects.Audit.ListDeletedProjects;

/// <summary>
/// Lists soft-deleted projects for administrator audit.
/// </summary>
public sealed record ListDeletedProjectsQuery(int Page = 1, int PageSize = 20)
    : IQuery<PagedResult<DeletedProjectDto>>;
