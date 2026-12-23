using Microsoft.EntityFrameworkCore;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.Infrastructure.Persistence.Repositories;

public sealed class ProjectReviewRepository : IProjectReviewRepository
{
    private readonly ZabanLabDbContext _dbContext;

    public ProjectReviewRepository(ZabanLabDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<IReadOnlyList<ProjectReview>> ListByProjectAsync(
        Guid projectId,
        int? round,
        CancellationToken cancellationToken = default) =>
        await _dbContext.ProjectReviews
            .AsNoTracking()
            .Where(review => review.ProjectId == projectId && (round == null || review.Round == round))
            .OrderByDescending(review => review.Round)
            .ThenBy(review => review.CreatedAtUtc)
            .ThenBy(review => review.Id)
            .ToListAsync(cancellationToken);

    public Task<ProjectReview?> GetAsync(
        Guid projectId,
        Guid reviewId,
        CancellationToken cancellationToken = default) =>
        _dbContext.ProjectReviews
            .FirstOrDefaultAsync(
                review => review.ProjectId == projectId && review.Id == reviewId,
                cancellationToken);

    public Task<bool> HasPendingForReviewerAsync(
        Guid projectId,
        int round,
        Guid reviewerUserId,
        CancellationToken cancellationToken = default) =>
        _dbContext.ProjectReviews.AnyAsync(
            review =>
                review.ProjectId == projectId &&
                review.Round == round &&
                review.ReviewerUserId == reviewerUserId &&
                review.Status == ReviewStatus.Pending,
            cancellationToken);

    public async Task<IReadOnlyList<ProjectReview>> ListPendingForRoundAsync(
        Guid projectId,
        int round,
        CancellationToken cancellationToken = default) =>
        await _dbContext.ProjectReviews
            .Where(review =>
                review.ProjectId == projectId &&
                review.Round == round &&
                review.Status == ReviewStatus.Pending)
            .OrderBy(review => review.CreatedAtUtc)
            .ThenBy(review => review.Id)
            .ToListAsync(cancellationToken);

    public async Task<(IReadOnlyList<ProjectReview> Items, int TotalCount)> ListForReviewerAsync(
        Guid reviewerUserId,
        ReviewStatus? status,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        // The project subquery uses the soft-delete query filter, so deleted projects are
        // hidden from the normal "my reviews" list.
        var query = _dbContext.ProjectReviews
            .AsNoTracking()
            .Where(review =>
                review.ReviewerUserId == reviewerUserId &&
                _dbContext.ResearchProjects.Any(project => project.Id == review.ProjectId));

        if (status is { } reviewStatus)
        {
            query = query.Where(review => review.Status == reviewStatus);
        }

        var totalCount = await query.CountAsync(cancellationToken);

        var items = await query
            .OrderByDescending(review => review.CreatedAtUtc)
            .ThenByDescending(review => review.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return (items, totalCount);
    }

    public async Task AddRangeAsync(
        IReadOnlyList<ProjectReview> reviews,
        CancellationToken cancellationToken = default)
    {
        await _dbContext.ProjectReviews.AddRangeAsync(reviews, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateAsync(ProjectReview review, CancellationToken cancellationToken = default)
    {
        _dbContext.ProjectReviews.Update(review);
        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateRangeAsync(
        IReadOnlyList<ProjectReview> reviews,
        CancellationToken cancellationToken = default)
    {
        foreach (var review in reviews)
        {
            _dbContext.ProjectReviews.Update(review);
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
    }
}
