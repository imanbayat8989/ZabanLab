using ZabanLab.Application.Common.Messaging;
using ZabanLab.Shared.Contracts;

namespace ZabanLab.Application.Modules.Projects.ListProjects;

/// <summary>
/// Lists projects with pagination, status filter, title search and sorting.
/// A researcher sees only their own projects; reviewers and administrators see all projects.
/// </summary>
public sealed record ListProjectsQuery(
    int Page = 1,
    int PageSize = 20,
    string? Status = null,
    string? Search = null,
    string SortBy = "createdAtUtc",
    string SortDirection = "desc") : IQuery<PagedResult<ProjectDto>>;
