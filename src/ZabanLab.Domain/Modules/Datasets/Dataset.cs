using System.Text.RegularExpressions;
using ZabanLab.Domain.Common;

namespace ZabanLab.Domain.Modules.Datasets;

/// <summary>
/// A research dataset inside one project. It owns collection identity and lifecycle;
/// versions hold the corpus snapshots.
/// </summary>
public sealed class Dataset : AuditableEntity
{
    public const int NameMaxLength = 200;
    public const int DescriptionMaxLength = 2000;
    public const int LanguageCodeMaxLength = 16;
    public const string DefaultLanguageCode = "fa";

    private static readonly Regex LanguageCodePattern = new(
        "^[a-z]{2,3}(-[a-z0-9]{2,8})*$",
        RegexOptions.CultureInvariant);

    private Dataset()
    {
    }

    private Dataset(Guid projectId, string name, string? description, string languageCode)
    {
        ProjectId = projectId;
        Name = name;
        Description = description;
        LanguageCode = languageCode;
        Status = DatasetStatus.Draft;
    }

    public Guid ProjectId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public string? Description { get; private set; }

    public string LanguageCode { get; private set; } = DefaultLanguageCode;

    public DatasetStatus Status { get; private set; }

    /// <summary>
    /// Highest version number ever allocated. It never decreases, so discarded numbers are not reused.
    /// </summary>
    public int LatestVersionNumber { get; private set; }

    public bool IsDeleted { get; private set; }

    public DateTimeOffset? DeletedAtUtc { get; private set; }

    public Guid? DeletedByUserId { get; private set; }

    public static Dataset Create(
        Guid projectId,
        string name,
        string? description = null,
        string? languageCode = null)
    {
        if (projectId == Guid.Empty)
        {
            throw new DomainValidationException("A dataset must belong to a project.");
        }

        return new Dataset(
            projectId,
            NormalizeName(name),
            NormalizeOptional(description, DescriptionMaxLength, "description"),
            NormalizeLanguageCode(languageCode, useDefaultWhenEmpty: true));
    }

    /// <summary>
    /// Replaces dataset metadata in Draft or Active. Returns true when a stored value changed.
    /// </summary>
    public bool UpdateMetadata(string name, string? description, string? languageCode)
    {
        EnsureContentEditable("changed");

        var normalizedName = NormalizeName(name);
        var normalizedDescription = NormalizeOptional(description, DescriptionMaxLength, "description");
        var normalizedLanguageCode = NormalizeLanguageCode(languageCode, useDefaultWhenEmpty: false);

        var changed =
            !string.Equals(Name, normalizedName, StringComparison.Ordinal) ||
            !string.Equals(Description, normalizedDescription, StringComparison.Ordinal) ||
            !string.Equals(LanguageCode, normalizedLanguageCode, StringComparison.Ordinal);

        if (!changed)
        {
            return false;
        }

        Name = normalizedName;
        Description = normalizedDescription;
        LanguageCode = normalizedLanguageCode;

        return true;
    }

    /// <summary>
    /// Allocates the next version number inside a version-creation workflow.
    /// </summary>
    public int AllocateNextVersionNumber()
    {
        EnsureNotDeleted("changed");

        if (Status is not (DatasetStatus.Draft or DatasetStatus.Active))
        {
            throw new DomainException(
                "New versions can only be created for a draft or active dataset.");
        }

        if (LatestVersionNumber == int.MaxValue)
        {
            throw new DomainException("The dataset version number limit was reached.");
        }

        LatestVersionNumber++;

        return LatestVersionNumber;
    }

    /// <summary>
    /// Moves a Draft dataset to Active when its first version is published.
    /// </summary>
    public void MarkActive()
    {
        EnsureNotDeleted("activated");

        if (Status != DatasetStatus.Draft)
        {
            throw new DomainException("Only a draft dataset can become active.");
        }

        Status = DatasetStatus.Active;
    }

    /// <summary>
    /// Moves an Active dataset to Deprecated. The handler also checks that no Draft version exists.
    /// </summary>
    public void Deprecate()
    {
        EnsureNotDeleted("deprecated");

        if (Status != DatasetStatus.Active)
        {
            throw new DomainException("Only an active dataset can be deprecated.");
        }

        Status = DatasetStatus.Deprecated;
    }

    /// <summary>
    /// Moves a Draft, Active or Deprecated dataset to Archived. Archived is terminal.
    /// </summary>
    public void Archive()
    {
        EnsureNotDeleted("archived");

        if (Status == DatasetStatus.Archived)
        {
            throw new DomainException("The dataset is already archived and cannot be reopened.");
        }

        Status = DatasetStatus.Archived;
    }

    /// <summary>
    /// Soft delete. Allowed from any non-deleted status; the status itself does not change.
    /// </summary>
    public void MarkDeleted(DateTimeOffset atUtc, Guid? byUserId)
    {
        if (IsDeleted)
        {
            throw new DomainException("The dataset is already deleted.");
        }

        IsDeleted = true;
        DeletedAtUtc = atUtc;
        DeletedByUserId = byUserId == Guid.Empty ? null : byUserId;
    }

    private void EnsureContentEditable(string action)
    {
        EnsureNotDeleted(action);

        if (Status is not (DatasetStatus.Draft or DatasetStatus.Active))
        {
            throw new DomainException($"A dataset with status {Status} cannot be {action}.");
        }
    }

    private void EnsureNotDeleted(string action)
    {
        if (IsDeleted)
        {
            throw new DomainException($"A deleted dataset cannot be {action}.");
        }
    }

    private static string NormalizeName(string name)
    {
        var trimmed = name?.Trim() ?? string.Empty;

        if (trimmed.Length == 0)
        {
            throw new DomainValidationException("A dataset name is required.");
        }

        if (trimmed.Length > NameMaxLength)
        {
            throw new DomainValidationException(
                $"A dataset name cannot be longer than {NameMaxLength} characters.");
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
            throw new DomainValidationException(
                $"A dataset {fieldName} cannot be longer than {maxLength} characters.");
        }

        return trimmed;
    }

    private static string NormalizeLanguageCode(string? value, bool useDefaultWhenEmpty)
    {
        var trimmed = value?.Trim();

        if (string.IsNullOrEmpty(trimmed))
        {
            if (useDefaultWhenEmpty)
            {
                return DefaultLanguageCode;
            }

            throw new DomainValidationException("A dataset language code is required.");
        }

        if (trimmed.Length > LanguageCodeMaxLength)
        {
            throw new DomainValidationException(
                $"A dataset language code cannot be longer than {LanguageCodeMaxLength} characters.");
        }

        var normalized = trimmed.ToLowerInvariant();

        if (!LanguageCodePattern.IsMatch(normalized))
        {
            throw new DomainValidationException(
                "A dataset language code must be a simple BCP-47 tag such as 'fa' or 'fa-IR'.");
        }

        return normalized;
    }
}
