using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Shared.Contracts;

namespace ZabanLab.Application.Modules.Projects.Audit.ListDeletedProjects;

public sealed class ListDeletedProjectsQueryHandler
    : IRequestHandler<ListDeletedProjectsQuery, PagedResult<DeletedProjectDto>>
{
    private readonly IResearchProjectRepository _projects;
    private readonly ICurrentUser _currentUser;

    public ListDeletedProjectsQueryHandler(
        IResearchProjectRepository projects,
        ICurrentUser currentUser)
    {
        _projects = projects;
        _currentUser = currentUser;
    }

    public async Task<PagedResult<DeletedProjectDto>> Handle(
        ListDeletedProjectsQuery request,
        CancellationToken cancellationToken)
    {
        ProjectAuthorization.RequireAuthenticatedUser(_currentUser);

        if (!ProjectAuthorization.IsAdministrator(_currentUser))
        {
            throw new ForbiddenException("Only an administrator can list deleted projects.");
        }

        var (items, totalCount) = await _projects.ListDeletedAsync(
            request.Page,
            request.PageSize,
            cancellationToken);

        return new PagedResult<DeletedProjectDto>(
            items.Select(project => project.ToDeletedDto()).ToArray(),
            request.Page,
            request.PageSize,
            totalCount);
    }
}
