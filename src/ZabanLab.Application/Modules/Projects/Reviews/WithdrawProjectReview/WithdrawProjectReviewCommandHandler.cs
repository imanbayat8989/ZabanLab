using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Domain.Common;
using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.Application.Modules.Projects.Reviews.WithdrawProjectReview;

public sealed class WithdrawProjectReviewCommandHandler
    : IRequestHandler<WithdrawProjectReviewCommand, ProjectDto>
{
    private readonly IResearchProjectRepository _projects;
    private readonly IProjectMemberRepository _members;
    private readonly IProjectReviewRepository _reviews;
    private readonly IProjectActivityRepository _activity;
    private readonly IProjectWorkflowExecutor _workflow;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;

    public WithdrawProjectReviewCommandHandler(
        IResearchProjectRepository projects,
        IProjectMemberRepository members,
        IProjectReviewRepository reviews,
        IProjectActivityRepository activity,
        IProjectWorkflowExecutor workflow,
        ICurrentUser currentUser,
        IDateTimeProvider clock)
    {
        _projects = projects;
        _members = members;
        _reviews = reviews;
        _activity = activity;
        _workflow = workflow;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<ProjectDto> Handle(
        WithdrawProjectReviewCommand request,
        CancellationToken cancellationToken)
    {
        var callerId = ProjectAuthorization.RequireAuthenticatedUser(_currentUser);

        return await _workflow.ExecuteWithProjectLockAsync(
            request.ProjectId,
            async ct =>
            {
                var project = await _projects.GetByIdAsync(request.ProjectId, ct)
                    ?? throw new NotFoundException("Research project", request.ProjectId);

                var callerMembership = await ProjectAuthorization.FindMembershipAsync(
                    _members, project.Id, callerId, ct);

                var callerRole = ProjectAuthorization.ResolveRole(project, callerId, callerMembership);

                ProjectAuthorization.RequirePermission(
                    project,
                    _currentUser,
                    callerId,
                    callerRole,
                    ProjectPermission.ManageLifecycle,
                    "Only the project owner or an administrator can withdraw a review.");

                if (project.Status != ProjectStatus.UnderReview)
                {
                    throw new DomainException("Only a project under review can withdraw its review.");
                }

                var round = project.ReviewRound;
                var now = _clock.UtcNow;
                var pending = await _reviews.ListPendingForRoundAsync(project.Id, round, ct);

                foreach (var review in pending)
                {
                    review.Cancel(now);
                }

                if (pending.Count > 0)
                {
                    await _reviews.UpdateRangeAsync(pending, ct);
                }

                project.WithdrawFromReview();
                await _projects.UpdateAsync(project, ct);

                await _activity.AddAsync(
                    ProjectActivity.Create(
                        project.Id,
                        callerId,
                        ProjectActivityType.ReviewWithdrawn,
                        $"Review round {round} was withdrawn.",
                        now),
                    ct);

                return project.ToDto();
            },
            cancellationToken);
    }
}
