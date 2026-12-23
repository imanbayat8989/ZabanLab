using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Domain.Common;
using ZabanLab.Domain.Modules.Identity;
using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.Application.Modules.Projects.Reviews.SubmitProjectForReview;

public sealed class SubmitProjectForReviewCommandHandler
    : IRequestHandler<SubmitProjectForReviewCommand, ProjectDto>
{
    private readonly IResearchProjectRepository _projects;
    private readonly IProjectMemberRepository _members;
    private readonly IProjectReviewRepository _reviews;
    private readonly IProjectActivityRepository _activity;
    private readonly IProjectWorkflowExecutor _workflow;
    private readonly IUserAccountService _accounts;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;

    public SubmitProjectForReviewCommandHandler(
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

    public async Task<ProjectDto> Handle(
        SubmitProjectForReviewCommand request,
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
                    "Only the project owner or an administrator can submit a project for review.");

                if (project.Status is not (ProjectStatus.Active or ProjectStatus.ChangesRequested))
                {
                    throw new DomainException(
                        "Only an active project or a project with requested changes can be submitted for review.");
                }

                var members = await _members.ListByProjectAsync(project.Id, ct);
                var reviewerMembers = members
                    .Where(member => member.Role == ProjectRole.Reviewer)
                    .OrderBy(member => member.CreatedAtUtc)
                    .ThenBy(member => member.UserId)
                    .ToArray();

                if (reviewerMembers.Length == 0)
                {
                    throw new RequestValidationException(new Dictionary<string, string[]>
                    {
                        ["Reviewers"] =
                        [
                            "The project needs at least one active project Reviewer with the global Reviewer role."
                        ]
                    });
                }

                var eligibleReviewerIds = new List<Guid>(reviewerMembers.Length);
                var errors = new List<string>();

                foreach (var reviewer in reviewerMembers)
                {
                    var account = await _accounts.FindByIdAsync(reviewer.UserId, ct);

                    if (account is null)
                    {
                        errors.Add($"User {reviewer.UserId}: the account does not exist.");
                    }
                    else if (!account.IsActive)
                    {
                        errors.Add($"User {reviewer.UserId}: the account is not active.");
                    }
                    else if (!account.Roles.Contains(RoleNames.Reviewer, StringComparer.Ordinal))
                    {
                        errors.Add($"User {reviewer.UserId}: the account does not have the global Reviewer role.");
                    }
                    else
                    {
                        eligibleReviewerIds.Add(reviewer.UserId);
                    }
                }

                if (errors.Count > 0)
                {
                    throw new RequestValidationException(new Dictionary<string, string[]>
                    {
                        ["Reviewers"] = errors.ToArray()
                    });
                }

                var round = project.SubmitForReview();

                var reviews = eligibleReviewerIds
                    .Select(reviewerId => ProjectReview.Create(project.Id, round, reviewerId, callerId))
                    .ToArray();

                await _reviews.AddRangeAsync(reviews, ct);
                await _projects.UpdateAsync(project, ct);

                await _activity.AddAsync(
                    ProjectActivity.Create(
                        project.Id,
                        callerId,
                        ProjectActivityType.SubmittedForReview,
                        $"Project submitted for review in round {round} with {reviews.Length} reviewer(s).",
                        _clock.UtcNow),
                    ct);

                return project.ToDto();
            },
            cancellationToken);
    }
}
