using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Domain.Modules.Identity;
using ZabanLab.Domain.Modules.Projects;
using ZabanLab.Shared.Contracts;

namespace ZabanLab.Application.Modules.Projects.ListProjects;

public sealed class ListProjectsQueryHandler : IRequestHandler<ListProjectsQuery, PagedResult<ProjectDto>>
{
    private readonly IResearchProjectRepository _projects;
    private readonly ICurrentUser _currentUser;

    public ListProjectsQueryHandler(IResearchProjectRepository projects, ICurrentUser currentUser)
    {
        _projects = projects;
        _currentUser = currentUser;
    }

    public async Task<PagedResult<ProjectDto>> Handle(
        ListProjectsQuery request,
        CancellationToken cancellationToken)
    {
        var userId = _currentUser.UserId
            ?? throw new UnauthorizedException("An authenticated user is required.");

        var seesEveryProject = _currentUser.IsInRole(RoleNames.Administrator) ||
                               _currentUser.IsInRole(RoleNames.Reviewer);

        var filter = new ProjectListFilter(
            request.Page,
            request.PageSize,
            seesEveryProject ? null : userId,
            ParseStatus(request.Status),
            string.IsNullOrWhiteSpace(request.Search) ? null : request.Search.Trim(),
            request.SortBy,
            string.Equals(request.SortDirection, "desc", StringComparison.OrdinalIgnoreCase),
            seesEveryProject ? null : userId);

        var (items, totalCount) = await _projects.ListAsync(filter, cancellationToken);

        return new PagedResult<ProjectDto>(
            items.Select(project => project.ToDto()).ToArray(),
            request.Page,
            request.PageSize,
            totalCount);
    }

    private static ProjectStatus? ParseStatus(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (Enum.TryParse<ProjectStatus>(value, true, out var status) && Enum.IsDefined(status))
        {
            return status;
        }

        throw new RequestValidationException(new Dictionary<string, string[]>
        {
            ["Status"] = [$"The status must be one of: {string.Join(", ", Enum.GetNames<ProjectStatus>())}."]
        });
    }
}
