using ZabanLab.Domain.Common;

namespace ZabanLab.Domain.Modules.Projects;

/// <summary>
/// One reviewer assignment in one review round of a project.
/// </summary>
public sealed class ProjectReview : AuditableEntity
{
    public const int CommentMaxLength = 2000;

    private ProjectReview()
    {
    }

    private ProjectReview(
        Guid projectId,
        int round,
        Guid reviewerUserId,
        Guid requestedByUserId)
    {
        ProjectId = projectId;
        Round = round;
        ReviewerUserId = reviewerUserId;
        RequestedByUserId = requestedByUserId;
        Status = ReviewStatus.Pending;
    }

    public Guid ProjectId { get; private set; }

    public int Round { get; private set; }

    public Guid ReviewerUserId { get; private set; }

    public Guid RequestedByUserId { get; private set; }

    public ReviewStatus Status { get; private set; }

    public string? Comment { get; private set; }

    public DateTimeOffset? DecidedAtUtc { get; private set; }

    public static ProjectReview Create(
        Guid projectId,
        int round,
        Guid reviewerUserId,
        Guid requestedByUserId)
    {
        if (projectId == Guid.Empty)
        {
            throw new DomainValidationException("A review must belong to a project.");
        }

        if (round < 1)
        {
            throw new DomainValidationException("A review round must be at least 1.");
        }

        if (reviewerUserId == Guid.Empty)
        {
            throw new DomainValidationException("A review must have a reviewer.");
        }

        if (requestedByUserId == Guid.Empty)
        {
            throw new DomainValidationException("A review must have a requester.");
        }

        return new ProjectReview(projectId, round, reviewerUserId, requestedByUserId);
    }

    public void Approve(string? comment, DateTimeOffset atUtc)
    {
        EnsurePending();

        Comment = NormalizeComment(comment);
        Status = ReviewStatus.Approved;
        DecidedAtUtc = atUtc;
    }

    public void RequestChanges(string comment, DateTimeOffset atUtc)
    {
        EnsurePending();

        var normalized = NormalizeComment(comment);

        if (normalized is null)
        {
            throw new DomainValidationException("A comment is required when changes are requested.");
        }

        Comment = normalized;
        Status = ReviewStatus.ChangesRequested;
        DecidedAtUtc = atUtc;
    }

    public void Cancel(DateTimeOffset atUtc)
    {
        EnsurePending();

        Status = ReviewStatus.Cancelled;
        DecidedAtUtc = atUtc;
    }

    private void EnsurePending()
    {
        if (Status != ReviewStatus.Pending)
        {
            throw new DomainException("Only a pending review can be changed or decided.");
        }
    }

    private static string? NormalizeComment(string? comment)
    {
        var trimmed = comment?.Trim();

        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        if (trimmed.Length > CommentMaxLength)
        {
            throw new DomainValidationException(
                $"A review comment cannot be longer than {CommentMaxLength} characters.");
        }

        return trimmed;
    }
}
