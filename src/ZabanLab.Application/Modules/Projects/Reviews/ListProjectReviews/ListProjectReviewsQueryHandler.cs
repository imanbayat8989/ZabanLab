using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.Application.Modules.Projects.Reviews.ListProjectReviews;

public sealed class ListProjectReviewsQueryHandler
    : IRequestHandler<ListProjectReviewsQuery, IReadOnlyList<ProjectReviewDto>>
{
    private readonly IResearchProjectRepository _projects;
    private readonly IProjectMemberRepository _members;
    private readonly IProjectReviewRepository _reviews;
    private readonly ICurrentUser _currentUser;

    public ListProjectReviewsQueryHandler(
        IResearchProjectRepository projects,
        IProjectMemberRepository members,
        IProjectReviewRepository reviews,
        ICurrentUser currentUser)
    {
        _projects = projects;
        _members = members;
        _reviews = reviews;
        _currentUser = currentUser;
    }

    public async Task<IReadOnlyList<ProjectReviewDto>> Handle(
        ListProjectReviewsQuery request,
        CancellationToken cancellationToken)
    {
        var callerId = ProjectAuthorization.RequireAuthenticatedUser(_currentUser);
        var isAdministrator = ProjectAuthorization.IsAdministrator(_currentUser);

        if (request.IncludeDeleted && !isAdministrator)
        {
            throw new ForbiddenException("Only an administrator can read deleted project history.");
        }

        var project = isAdministrator && request.IncludeDeleted
            ? await _projects.GetByIdIncludingDeletedAsync(request.ProjectId, cancellationToken)
            : await _projects.GetByIdAsync(request.ProjectId, cancellationToken);

        if (project is null)
        {
            throw new NotFoundException("Research project", request.ProjectId);
        }

        var membership = await ProjectAuthorization.FindMembershipAsync(
            _members, project.Id, callerId, cancellationToken);

        var role = ProjectAuthorization.ResolveRole(project, callerId, membership);

        ProjectAuthorization.RequirePermission(
            project,
            _currentUser,
            callerId,
            role,
            ProjectPermission.ViewReviews,
            "You are not allowed to read the reviews of this project.");

        var reviews = await _reviews.ListByProjectAsync(project.Id, request.Round, cancellationToken);

        if (!isAdministrator && role == ProjectRole.Reviewer)
        {
            reviews = reviews
                .Where(review => review.ReviewerUserId == callerId)
                .ToArray();
        }

        return reviews
            .Select(review => review.ToDto(project.Name))
            .ToArray();
    }
}
