using ZabanLab.Domain.Common;

namespace ZabanLab.Domain.Modules.Datasets;

/// <summary>
/// One version of a dataset: an editable Draft, an immutable Published snapshot or
/// an immutable Discarded record.
/// </summary>
public sealed class DatasetVersion : AuditableEntity
{
    public const int DescriptionMaxLength = 2000;
    public const int SourceMaxLength = 2000;
    public const int LicenseMaxLength = 100;
    public const int SourceUrlMaxLength = 500;
    public const int CitationMaxLength = 1000;

    private DatasetVersion()
    {
    }

    private DatasetVersion(
        Guid datasetId,
        int versionNumber,
        string? description,
        string? source,
        string? license,
        string? sourceUrl,
        string? citation)
    {
        DatasetId = datasetId;
        VersionNumber = versionNumber;
        Description = description;
        Source = source;
        License = license;
        SourceUrl = sourceUrl;
        Citation = citation;
        Status = DatasetVersionStatus.Draft;
        ContentRevision = 1;
    }

    public Guid DatasetId { get; private set; }

    public int VersionNumber { get; private set; }

    public DatasetVersionStatus Status { get; private set; }

    public string? Description { get; private set; }

    public string? Source { get; private set; }

    public string? License { get; private set; }

    public string? SourceUrl { get; private set; }

    public string? Citation { get; private set; }

    public int ContentRevision { get; private set; }

    public DateTimeOffset? PublishedAtUtc { get; private set; }

    public Guid? PublishedByUserId { get; private set; }

    public DateTimeOffset? DiscardedAtUtc { get; private set; }

    public static DatasetVersion CreateDraft(
        Guid datasetId,
        int versionNumber,
        string? description = null,
        string? source = null,
        string? license = null,
        string? sourceUrl = null,
        string? citation = null)
    {
        if (datasetId == Guid.Empty)
        {
            throw new DomainValidationException("A version must belong to a dataset.");
        }

        if (versionNumber < 1)
        {
            throw new DomainValidationException("A version number must be at least 1.");
        }

        return new DatasetVersion(
            datasetId,
            versionNumber,
            NormalizeOptional(description, DescriptionMaxLength, "description"),
            NormalizeOptional(source, SourceMaxLength, "source"),
            NormalizeOptional(license, LicenseMaxLength, "license"),
            NormalizeSourceUrl(sourceUrl),
            NormalizeOptional(citation, CitationMaxLength, "citation"));
    }

    /// <summary>
    /// Replaces Draft provenance metadata. A stored-value change increments ContentRevision once.
    /// </summary>
    public bool UpdateMetadata(
        string? description,
        string? source,
        string? license,
        string? sourceUrl,
        string? citation)
    {
        EnsureDraft("changed");

        var normalizedDescription = NormalizeOptional(description, DescriptionMaxLength, "description");
        var normalizedSource = NormalizeOptional(source, SourceMaxLength, "source");
        var normalizedLicense = NormalizeOptional(license, LicenseMaxLength, "license");
        var normalizedSourceUrl = NormalizeSourceUrl(sourceUrl);
        var normalizedCitation = NormalizeOptional(citation, CitationMaxLength, "citation");

        var changed =
            !string.Equals(Description, normalizedDescription, StringComparison.Ordinal) ||
            !string.Equals(Source, normalizedSource, StringComparison.Ordinal) ||
            !string.Equals(License, normalizedLicense, StringComparison.Ordinal) ||
            !string.Equals(SourceUrl, normalizedSourceUrl, StringComparison.Ordinal) ||
            !string.Equals(Citation, normalizedCitation, StringComparison.Ordinal);

        if (!changed)
        {
            return false;
        }

        Description = normalizedDescription;
        Source = normalizedSource;
        License = normalizedLicense;
        SourceUrl = normalizedSourceUrl;
        Citation = normalizedCitation;
        RegisterContentChange();

        return true;
    }

    /// <summary>
    /// Records one committed content change. Used after document or asset changes in Draft.
    /// </summary>
    public void RegisterContentChange()
    {
        EnsureDraft("changed");

        if (ContentRevision == int.MaxValue)
        {
            throw new DomainException("The dataset version content revision limit was reached.");
        }

        ContentRevision++;
    }

    public void MarkPublished(DateTimeOffset atUtc, Guid byUserId)
    {
        EnsureDraft("published");

        if (byUserId == Guid.Empty)
        {
            throw new DomainValidationException("A publishing user is required.");
        }

        Status = DatasetVersionStatus.Published;
        PublishedAtUtc = atUtc;
        PublishedByUserId = byUserId;
    }

    public void MarkDiscarded(DateTimeOffset atUtc)
    {
        EnsureDraft("discarded");

        Status = DatasetVersionStatus.Discarded;
        DiscardedAtUtc = atUtc;
    }

    private void EnsureDraft(string action)
    {
        if (Status == DatasetVersionStatus.Published)
        {
            throw new DomainException($"A published version cannot be {action}.");
        }

        if (Status == DatasetVersionStatus.Discarded)
        {
            throw new DomainException($"A discarded version cannot be {action}.");
        }

        if (Status != DatasetVersionStatus.Draft)
        {
            throw new DomainException($"Only a draft version can be {action}.");
        }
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
                $"A dataset version {fieldName} cannot be longer than {maxLength} characters.");
        }

        return trimmed;
    }

    private static string? NormalizeSourceUrl(string? value)
    {
        var trimmed = NormalizeOptional(value, SourceUrlMaxLength, "source URL");

        if (trimmed is null)
        {
            return null;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new DomainValidationException(
                "A dataset version source URL must be an absolute http or https URL.");
        }

        return trimmed;
    }
}
