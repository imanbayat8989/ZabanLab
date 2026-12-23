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
    /// The project title. It is unique per owner.
    /// </summary>
    public string Name { get; private set; } = string.Empty;

    public string? Description { get; private set; }

    public string? Objectives { get; private set; }

    public string? Methodology { get; private set; }

    public Guid OwnerId { get; private set; }

    public ProjectStatus Status { get; private set; }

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
        EnsureNotArchived("renamed");

        Name = NormalizeName(name);
    }

    /// <summary>
    /// Replaces the editable content of the project in one step.
    /// </summary>
    public void UpdateDetails(
        string name,
        string? description,
        string? objectives,
        string? methodology)
    {
        EnsureNotArchived("changed");

        Name = NormalizeName(name);
        Description = NormalizeOptional(description, DescriptionMaxLength, "description");
        Objectives = NormalizeOptional(objectives, ObjectivesMaxLength, "objectives");
        Methodology = NormalizeOptional(methodology, MethodologyMaxLength, "methodology");
    }

    public void Activate() => ChangeStatus(ProjectStatus.Active);

    public void Archive() => ChangeStatus(ProjectStatus.Archived);

    /// <summary>
    /// Moves the project to a new status. Archived is terminal: an archived project cannot
    /// go back to Draft or Active.
    /// </summary>
    public void ChangeStatus(ProjectStatus status)
    {
        if (!Enum.IsDefined(status))
        {
            throw new DomainValidationException("Unknown project status.");
        }

        if (Status == status)
        {
            return;
        }

        if (Status == ProjectStatus.Archived)
        {
            throw new DomainException("An archived project cannot change status.");
        }

        Status = status;
    }

    private void EnsureNotArchived(string action)
    {
        if (Status == ProjectStatus.Archived)
        {
            throw new DomainException($"An archived project cannot be {action}.");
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
