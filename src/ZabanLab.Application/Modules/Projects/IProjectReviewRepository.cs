using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.Application.Modules.Projects;

/// <summary>
/// Persistence contract for project review assignments.
/// </summary>
public interface IProjectReviewRepository
{
    Task<IReadOnlyList<ProjectReview>> ListByProjectAsync(
        Guid projectId,
        int? round,
        CancellationToken cancellationToken = default);

    Task<ProjectReview?> GetAsync(
        Guid projectId,
        Guid reviewId,
        CancellationToken cancellationToken = default);

    Task<bool> HasPendingForReviewerAsync(
        Guid projectId,
        int round,
        Guid reviewerUserId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ProjectReview>> ListPendingForRoundAsync(
        Guid projectId,
        int round,
        CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<ProjectReview> Items, int TotalCount)> ListForReviewerAsync(
        Guid reviewerUserId,
        ReviewStatus? status,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task AddRangeAsync(
        IReadOnlyList<ProjectReview> reviews,
        CancellationToken cancellationToken = default);

    Task UpdateAsync(ProjectReview review, CancellationToken cancellationToken = default);

    Task UpdateRangeAsync(
        IReadOnlyList<ProjectReview> reviews,
        CancellationToken cancellationToken = default);
}
