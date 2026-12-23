using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Shared.Contracts;

namespace ZabanLab.Application.Modules.Projects.Reviews.ListMyReviews;

public sealed class ListMyReviewsQueryHandler
    : IRequestHandler<ListMyReviewsQuery, PagedResult<ProjectReviewDto>>
{
    private readonly IResearchProjectRepository _projects;
    private readonly IProjectReviewRepository _reviews;
    private readonly ICurrentUser _currentUser;

    public ListMyReviewsQueryHandler(
        IResearchProjectRepository projects,
        IProjectReviewRepository reviews,
        ICurrentUser currentUser)
    {
        _projects = projects;
        _reviews = reviews;
        _currentUser = currentUser;
    }

    public async Task<PagedResult<ProjectReviewDto>> Handle(
        ListMyReviewsQuery request,
        CancellationToken cancellationToken)
    {
        var callerId = ProjectAuthorization.RequireAuthenticatedUser(_currentUser);

        if (!ProjectAuthorization.IsGlobalReviewer(_currentUser))
        {
            throw new ForbiddenException("Only a global Reviewer can list assigned reviews.");
        }

        var status = ProjectRequestParsing.ParseReviewStatus(request.Status);

        var (items, totalCount) = await _reviews.ListForReviewerAsync(
            callerId,
            status,
            request.Page,
            request.PageSize,
            cancellationToken);

        var projectNames = new Dictionary<Guid, string>();

        foreach (var projectId in items.Select(review => review.ProjectId).Distinct())
        {
            var project = await _projects.GetByIdAsync(projectId, cancellationToken);
            projectNames[projectId] = project?.Name ?? string.Empty;
        }

        var dtos = items
            .Select(review => review.ToDto(projectNames.GetValueOrDefault(review.ProjectId, string.Empty)))
            .ToArray();

        return new PagedResult<ProjectReviewDto>(
            dtos,
            request.Page,
            request.PageSize,
            totalCount);
    }
}
