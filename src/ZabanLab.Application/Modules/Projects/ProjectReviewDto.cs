using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.Application.Modules.Projects;

/// <summary>
/// Public shape of one reviewer assignment in a review round.
/// </summary>
public sealed record ProjectReviewDto(
    Guid Id,
    Guid ProjectId,
    string ProjectName,
    int Round,
    Guid ReviewerUserId,
    Guid RequestedByUserId,
    string Status,
    string? Comment,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? DecidedAtUtc);

internal static class ProjectReviewMappings
{
    public static ProjectReviewDto ToDto(this ProjectReview review, string projectName) =>
        new(
            review.Id,
            review.ProjectId,
            projectName,
            review.Round,
            review.ReviewerUserId,
            review.RequestedByUserId,
            review.Status.ToString(),
            review.Comment,
            review.CreatedAtUtc,
            review.DecidedAtUtc);
}
