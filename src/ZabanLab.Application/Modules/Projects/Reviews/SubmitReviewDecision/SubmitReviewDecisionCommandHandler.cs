using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.Application.Modules.Projects.Reviews.SubmitReviewDecision;

public sealed class SubmitReviewDecisionCommandHandler
    : IRequestHandler<SubmitReviewDecisionCommand, ProjectReviewDto>
{
    private readonly IResearchProjectRepository _projects;
    private readonly IProjectMemberRepository _members;
    private readonly IProjectReviewRepository _reviews;
    private readonly IProjectActivityRepository _activity;
    private readonly IProjectWorkflowExecutor _workflow;
    private readonly IUserAccountService _accounts;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;

    public SubmitReviewDecisionCommandHandler(
        IResearchProjectRepository projects,
        IProjectMemberRepository members,
        IProjectReviewRepository reviews,
        IProjectActivityRepository activity,
        IProjectWorkflowExecutor workflow,
        IUserAccountService accounts,
        ICurrentUser currentUser,
        IDateTimeProvider clock)
    {
        _projects = projects;
        _members = members;
        _reviews = reviews;
        _activity = activity;
        _workflow = workflow;
        _accounts = accounts;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<ProjectReviewDto> Handle(
        SubmitReviewDecisionCommand request,
        CancellationToken cancellationToken)
    {
        var callerId = ProjectAuthorization.RequireAuthenticatedUser(_currentUser);

        var approve = string.Equals(request.Decision, "Approve", StringComparison.OrdinalIgnoreCase);
        var requestChanges = string.Equals(request.Decision, "RequestChanges", StringComparison.OrdinalIgnoreCase);

        if (!approve && !requestChanges)
        {
            throw new RequestValidationException(new Dictionary<string, string[]>
            {
                ["Decision"] = ["The decision must be Approve or RequestChanges."]
            });
        }

        if (requestChanges && string.IsNullOrWhiteSpace(request.Comment))
        {
            throw new RequestValidationException(new Dictionary<string, string[]>
            {
                ["Comment"] = ["A comment is required when changes are requested."]
            });
        }

        return await _workflow.ExecuteWithProjectLockAsync(
            request.ProjectId,
            async ct =>
            {
                var project = await _projects.GetByIdAsync(request.ProjectId, ct)
                    ?? throw new NotFoundException("Research project", request.ProjectId);

                var review = await _reviews.GetAsync(project.Id, request.ReviewId, ct)
                    ?? throw new NotFoundException("Project review", request.ReviewId);

                // Administrator status does not bypass these reviewer checks.
                if (review.ReviewerUserId != callerId)
                {
                    throw new ForbiddenException("Only the assigned reviewer can decide this review.");
                }

                var account = await _accounts.FindByIdAsync(callerId, ct);

                if (!ProjectAuthorization.IsEligibleReviewerAccount(account))
                {
                    throw new ForbiddenException("Only an active global Reviewer can decide this review.");
                }

                var membership = await _members.GetAsync(project.Id, callerId, ct);

                if (membership is null || membership.Role != ProjectRole.Reviewer)
                {
                    throw new ForbiddenException("Only an assigned project Reviewer can decide this review.");
                }

                if (review.Status != ReviewStatus.Pending)
                {
                    throw new ConflictException("Only a pending review can be decided.");
                }

                if (project.Status != ProjectStatus.UnderReview)
                {
                    throw new ConflictException("The project is not under review.");
                }

                var now = _clock.UtcNow;
                var pending = await _reviews.ListPendingForRoundAsync(project.Id, review.Round, ct);
                var pendingOthers = pending.Where(other => other.Id != review.Id).ToArray();

                if (approve)
                {
                    review.Approve(request.Comment, now);
                    await _reviews.UpdateAsync(review, ct);

                    if (pendingOthers.Length == 0)
                    {
                        project.ApproveReview();
                        await _projects.UpdateAsync(project, ct);
                    }

                    await _activity.AddAsync(
                        ProjectActivity.Create(
                            project.Id,
                            callerId,
                            ProjectActivityType.ReviewApproved,
                            $"Reviewer approved review in round {review.Round}.",
                            now),
                        ct);
                }
                else
                {
                    review.RequestChanges(request.Comment!, now);

                    foreach (var other in pendingOthers)
                    {
                        other.Cancel(now);
                    }

                    if (pendingOthers.Length > 0)
                    {
                        await _reviews.UpdateRangeAsync(pendingOthers, ct);
                    }

                    await _reviews.UpdateAsync(review, ct);

                    project.RequestChanges();
                    await _projects.UpdateAsync(project, ct);

                    await _activity.AddAsync(
                        ProjectActivity.Create(
                            project.Id,
                            callerId,
                            ProjectActivityType.ReviewChangesRequested,
                            $"Reviewer requested changes in round {review.Round}.",
                            now),
                        ct);
                }

                return review.ToDto(project.Name);
            },
            cancellationToken);
    }
}
