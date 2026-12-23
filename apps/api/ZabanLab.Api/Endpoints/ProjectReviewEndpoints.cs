using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Application.Modules.Projects.Reviews.ListMyReviews;
using ZabanLab.Application.Modules.Projects.Reviews.ListProjectReviews;
using ZabanLab.Application.Modules.Projects.Reviews.SubmitProjectForReview;
using ZabanLab.Application.Modules.Projects.Reviews.SubmitReviewDecision;
using ZabanLab.Application.Modules.Projects.Reviews.WithdrawProjectReview;
using ZabanLab.Infrastructure;
using ZabanLab.Shared.Contracts;

namespace ZabanLab.Api.Endpoints;

/// <summary>
/// Review workflow: submission, withdrawal, rounds, decisions and reviewer assignments.
/// </summary>
public static class ProjectReviewEndpoints
{
    public static RouteGroupBuilder MapProjectReviewEndpoints(this RouteGroupBuilder group)
    {
        var projects = group.MapGroup("/projects").WithTags("Project Reviews");
        var reviews = group.MapGroup("/reviews").WithTags("Project Reviews");

        projects.MapPost("/{projectId:guid}/submit-for-review", async (
                Guid projectId,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var project = await sender.SendAsync(
                    new SubmitProjectForReviewCommand(projectId),
                    cancellationToken);

                return Results.Ok(project);
            })
            .RequireAuthorization()
            .WithName("SubmitProjectForReview")
            .WithSummary("Submits a project for review in a new round.")
            .WithDescription(
                "Only the project owner or an administrator can submit. The project must be Active " +
                "or ChangesRequested. Every project Reviewer member must be active and hold the " +
                "global Reviewer role; otherwise validation fails with the Reviewers detail. " +
                "The review round number increases by one and one Pending assignment is created " +
                "per eligible Reviewer.")
            .Produces<ProjectDto>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiResponse>(StatusCodes.Status409Conflict);

        projects.MapPost("/{projectId:guid}/withdraw-review", async (
                Guid projectId,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var project = await sender.SendAsync(
                    new WithdrawProjectReviewCommand(projectId),
                    cancellationToken);

                return Results.Ok(project);
            })
            .RequireAuthorization()
            .WithName("WithdrawProjectReview")
            .WithSummary("Withdraws the current review round.")
            .WithDescription(
                "Only the project owner or an administrator can withdraw. The project returns to " +
                "Active. Every Pending review of the current round becomes Cancelled. The round " +
                "number does not change and is not reused.")
            .Produces<ProjectDto>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiResponse>(StatusCodes.Status409Conflict);

        projects.MapGet("/{projectId:guid}/reviews", async (
                Guid projectId,
                int? round,
                bool? includeDeleted,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var result = await sender.SendAsync(
                    new ListProjectReviewsQuery(projectId, round, includeDeleted ?? false),
                    cancellationToken);

                return Results.Ok(result);
            })
            .RequireAuthorization()
            .WithName("ListProjectReviews")
            .WithSummary("Lists the review assignments of a project.")
            .WithDescription(
                "The owner and administrators see all rounds. A project Reviewer member sees only " +
                "their own assignments. Filter with round. Administrator audit can read a deleted " +
                "project with includeDeleted=true; other callers receive 403.")
            .Produces<IReadOnlyList<ProjectReviewDto>>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound);

        projects.MapPost("/{projectId:guid}/reviews/{reviewId:guid}/decision", async (
                Guid projectId,
                Guid reviewId,
                SubmitReviewDecisionRequest request,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var review = await sender.SendAsync(
                    new SubmitReviewDecisionCommand(projectId, reviewId, request.Decision, request.Comment),
                    cancellationToken);

                return Results.Ok(review);
            })
            .RequireAuthorization()
            .WithName("SubmitReviewDecision")
            .WithSummary("Records an Approve or RequestChanges decision on a review.")
            .WithDescription(
                "Only the assigned reviewer can decide. The caller must be active, must hold the " +
                "global Reviewer role and must be a project Reviewer member. Administrator status " +
                "does not bypass these checks. RequestChanges requires a comment, cancels other " +
                "Pending reviews of the round and moves the project to ChangesRequested. The last " +
                "approval moves the project to Approved.")
            .Produces<ProjectReviewDto>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiResponse>(StatusCodes.Status409Conflict);

        reviews.MapGet("/mine", async (
                string? status,
                int? page,
                int? pageSize,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var result = await sender.SendAsync(
                    new ListMyReviewsQuery(status, page ?? 1, pageSize ?? 20),
                    cancellationToken);

                return Results.Ok(result);
            })
            .RequireAuthorization(AuthorizationPolicies.ReviewerOnly)
            .WithName("ListMyReviews")
            .WithSummary("Lists the review assignments of the authenticated Reviewer.")
            .WithDescription(
                "Global Reviewers can list their own assignments across projects and rounds. " +
                "Filter with status and paginate with page and pageSize.")
            .Produces<PagedResult<ProjectReviewDto>>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden);

        return group;
    }
}

/// <summary>Body of <c>POST /api/v1/projects/{projectId}/reviews/{reviewId}/decision</c>.</summary>
public sealed record SubmitReviewDecisionRequest(string Decision, string? Comment);
