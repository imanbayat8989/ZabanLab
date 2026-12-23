using ZabanLab.Application.Modules.Projects;
using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.UnitTests.TestDoubles;

internal sealed class InMemoryProjectMemberRepository : IProjectMemberRepository
{
    public List<ProjectMember> Members { get; } = [];

    public Task<IReadOnlyList<ProjectMember>> ListByProjectAsync(
        Guid projectId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<ProjectMember>>(
            Members.Where(member => member.ProjectId == projectId).ToArray());

    public Task<ProjectMember?> GetAsync(
        Guid projectId,
        Guid userId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Members.FirstOrDefault(member =>
            member.ProjectId == projectId && member.UserId == userId));

    public Task AddAsync(ProjectMember member, CancellationToken cancellationToken = default)
    {
        Members.Add(member);
        return Task.CompletedTask;
    }

    public Task UpdateAsync(ProjectMember member, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    public Task RemoveAsync(ProjectMember member, CancellationToken cancellationToken = default)
    {
        Members.Remove(member);
        return Task.CompletedTask;
    }
}

internal sealed class InMemoryProjectReviewRepository : IProjectReviewRepository
{
    public List<ProjectReview> Reviews { get; } = [];

    public Task<IReadOnlyList<ProjectReview>> ListByProjectAsync(
        Guid projectId,
        int? round,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<ProjectReview>>(
            Reviews.Where(review =>
                    review.ProjectId == projectId && (round == null || review.Round == round))
                .OrderByDescending(review => review.Round)
                .ThenBy(review => review.CreatedAtUtc)
                .ToArray());

    public Task<ProjectReview?> GetAsync(
        Guid projectId,
        Guid reviewId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Reviews.FirstOrDefault(review =>
            review.ProjectId == projectId && review.Id == reviewId));

    public Task<bool> HasPendingForReviewerAsync(
        Guid projectId,
        int round,
        Guid reviewerUserId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Reviews.Any(review =>
            review.ProjectId == projectId &&
            review.Round == round &&
            review.ReviewerUserId == reviewerUserId &&
            review.Status == ReviewStatus.Pending));

    public Task<IReadOnlyList<ProjectReview>> ListPendingForRoundAsync(
        Guid projectId,
        int round,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<ProjectReview>>(
            Reviews.Where(review =>
                    review.ProjectId == projectId &&
                    review.Round == round &&
                    review.Status == ReviewStatus.Pending)
                .ToArray());

    public Task<(IReadOnlyList<ProjectReview> Items, int TotalCount)> ListForReviewerAsync(
        Guid reviewerUserId,
        ReviewStatus? status,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var query = Reviews
            .Where(review => review.ReviewerUserId == reviewerUserId)
            .Where(review => status == null || review.Status == status)
            .OrderByDescending(review => review.CreatedAtUtc)
            .ToArray();

        var items = query.Skip((page - 1) * pageSize).Take(pageSize).ToArray();
        return Task.FromResult(((IReadOnlyList<ProjectReview>)items, query.Length));
    }

    public Task AddRangeAsync(
        IReadOnlyList<ProjectReview> reviews,
        CancellationToken cancellationToken = default)
    {
        Reviews.AddRange(reviews);
        return Task.CompletedTask;
    }

    public Task UpdateAsync(ProjectReview review, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    public Task UpdateRangeAsync(
        IReadOnlyList<ProjectReview> reviews,
        CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}

internal sealed class InMemoryProjectActivityRepository : IProjectActivityRepository
{
    public List<ProjectActivity> Activities { get; } = [];

    public Task AddAsync(ProjectActivity activity, CancellationToken cancellationToken = default)
    {
        Activities.Add(activity);
        return Task.CompletedTask;
    }

    public Task<(IReadOnlyList<ProjectActivity> Items, int TotalCount)> ListAsync(
        Guid projectId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var query = Activities
            .Where(activity => activity.ProjectId == projectId)
            .OrderByDescending(activity => activity.CreatedAtUtc)
            .ToArray();

        var items = query.Skip((page - 1) * pageSize).Take(pageSize).ToArray();
        return Task.FromResult(((IReadOnlyList<ProjectActivity>)items, query.Length));
    }
}

internal sealed class InMemoryProjectWorkflowExecutor : IProjectWorkflowExecutor
{
    public Task<T> ExecuteWithProjectLockAsync<T>(
        Guid projectId,
        Func<CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken = default) =>
        operation(cancellationToken);

    public Task<T> ExecuteInTransactionAsync<T>(
        Func<CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken = default) =>
        operation(cancellationToken);
}
