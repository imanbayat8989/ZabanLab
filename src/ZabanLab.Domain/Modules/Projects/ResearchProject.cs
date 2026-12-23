using ZabanLab.Domain.Common;

namespace ZabanLab.Domain.Modules.Projects;

/// <summary>
/// A research project: the container for datasets, analysis runs and evaluations.
/// </summary>
public sealed class ResearchProject : AuditableEntity
{
    public const int NameMaxLength = 200;
    public const int DescriptionMaxLength = 2000;
    public const int ObjectivesMaxLength = 2000;
    public const int MethodologyMaxLength = 4000;

    private ResearchProject()
    {
    }

    private ResearchProject(string name, string? description, string? objectives, string? methodology, Guid ownerId)
    {
        Name = name;
        Description = description;
        Objectives = objectives;
        Methodology = methodology;
        OwnerId = ownerId;
        Status = ProjectStatus.Draft;
    }

    /// <summary>
    /// The project title. It is unique per owner among projects that are not deleted.
    /// </summary>
    public string Name { get; private set; } = string.Empty;

    public string? Description { get; private set; }

    public string? Objectives { get; private set; }

    public string? Methodology { get; private set; }

    public Guid OwnerId { get; private set; }

    public ProjectStatus Status { get; private set; }

    /// <summary>
    /// The highest review round number issued for this project. It starts at 0.
    /// </summary>
    public int ReviewRound { get; private set; }

    public bool IsDeleted { get; private set; }

    public DateTimeOffset? DeletedAtUtc { get; private set; }

    public Guid? DeletedByUserId { get; private set; }

    public static ResearchProject Create(
        string name,
        string? description,
        Guid ownerId,
        string? objectives = null,
        string? methodology = null)
    {
        var normalizedName = NormalizeName(name);

        if (ownerId == Guid.Empty)
        {
            throw new DomainValidationException("A project must have an owner.");
        }

        return new ResearchProject(
            normalizedName,
            NormalizeOptional(description, DescriptionMaxLength, "description"),
            NormalizeOptional(objectives, ObjectivesMaxLength, "objectives"),
            NormalizeOptional(methodology, MethodologyMaxLength, "methodology"),
            ownerId);
    }

    public void Rename(string name)
    {
        EnsureContentEditable("renamed");

        Name = NormalizeName(name);
    }

    /// <summary>
    /// Replaces the editable content of the project in one step.
    /// Content is read-only while the project is under review, approved or archived.
    /// </summary>
    public void UpdateDetails(
        string name,
        string? description,
        string? objectives,
        string? methodology)
    {
        EnsureContentEditable("changed");

        Name = NormalizeName(name);
        Description = NormalizeOptional(description, DescriptionMaxLength, "description");
        Objectives = NormalizeOptional(objectives, ObjectivesMaxLength, "objectives");
        Methodology = NormalizeOptional(methodology, MethodologyMaxLength, "methodology");
    }

    public void Activate() => ChangeStatus(ProjectStatus.Active);

    public void Archive() => ChangeStatus(ProjectStatus.Archived);

    /// <summary>
    /// Direct status changes support only Draft, Active and Archived. Review states are
    /// reached through the review workflow so no caller can bypass it.
    /// </summary>
    public void ChangeStatus(ProjectStatus status)
    {
        if (!Enum.IsDefined(status))
        {
            throw new DomainValidationException("Unknown project status.");
        }

        EnsureNotDeleted("changed");

        if (Status == status)
        {
            return;
        }

        if (Status == ProjectStatus.Archived)
        {
            throw new DomainException("An archived project cannot change status.");
        }

        if (status is ProjectStatus.UnderReview or ProjectStatus.ChangesRequested or ProjectStatus.Approved)
        {
            throw new DomainException("Review statuses are changed only by the review workflow.");
        }

        if (Status is ProjectStatus.UnderReview or ProjectStatus.Approved)
        {
            throw new DomainException("A project under review or approved cannot change status directly.");
        }

        if (status == ProjectStatus.Draft)
        {
            throw new DomainException("A project cannot move back to Draft.");
        }

        if (Status == ProjectStatus.ChangesRequested && status != ProjectStatus.Archived)
        {
            throw new DomainException(
                "A project with requested changes can only be submitted for review again or archived.");
        }

        Status = status;
    }

    /// <summary>
    /// Starts a new review round and moves the project to UnderReview.
    /// </summary>
    /// <returns>The new round number.</returns>
    public int SubmitForReview()
    {
        EnsureNotDeleted("submitted for review");

        if (Status is not (ProjectStatus.Active or ProjectStatus.ChangesRequested))
        {
            throw new DomainException(
                "Only an active project or a project with requested changes can be submitted for review.");
        }

        ReviewRound++;
        Status = ProjectStatus.UnderReview;

        return ReviewRound;
    }

    public void WithdrawFromReview()
    {
        EnsureNotDeleted("withdrawn from review");

        if (Status != ProjectStatus.UnderReview)
        {
            throw new DomainException("Only a project under review can withdraw its review.");
        }

        Status = ProjectStatus.Active;
    }

    public void ApproveReview()
    {
        EnsureNotDeleted("approved");

        if (Status != ProjectStatus.UnderReview)
        {
            throw new DomainException("Only a project under review can be approved.");
        }

        Status = ProjectStatus.Approved;
    }

    public void RequestChanges()
    {
        EnsureNotDeleted("changed");

        if (Status != ProjectStatus.UnderReview)
        {
            throw new DomainException("Only a project under review can receive a change request.");
        }

        Status = ProjectStatus.ChangesRequested;
    }

    /// <summary>
    /// Soft delete. The row stays in the database so members, reviews and activity remain.
    /// </summary>
    public void MarkDeleted(DateTimeOffset atUtc, Guid? byUserId)
    {
        if (IsDeleted)
        {
            throw new DomainException("The project is already deleted.");
        }

        IsDeleted = true;
        DeletedAtUtc = atUtc;
        DeletedByUserId = byUserId == Guid.Empty ? null : byUserId;
    }

    private void EnsureContentEditable(string action)
    {
        EnsureNotDeleted(action);

        if (Status is ProjectStatus.UnderReview or ProjectStatus.Approved)
        {
            throw new DomainException($"A project with status {Status} cannot be {action}.");
        }

        if (Status == ProjectStatus.Archived)
        {
            throw new DomainException($"An archived project cannot be {action}.");
        }
    }

    private void EnsureNotDeleted(string action)
    {
        if (IsDeleted)
        {
            throw new DomainException($"A deleted project cannot be {action}.");
        }
    }

    private static string NormalizeName(string name)
    {
        var trimmed = name?.Trim() ?? string.Empty;

        if (trimmed.Length == 0)
        {
            throw new DomainValidationException("A project name is required.");
        }

        if (trimmed.Length > NameMaxLength)
        {
            throw new DomainValidationException($"A project name cannot be longer than {NameMaxLength} characters.");
        }

        return trimmed;
    }

    private static string? NormalizeOptional(string? value, int maxLength, string fieldName)
    {
        var trimmed = value?.Trim();

        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        if (trimmed.Length > maxLength)
        {
            throw new DomainValidationException($"A project {fieldName} cannot be longer than {maxLength} characters.");
        }

        return trimmed;
    }
}
