using ZabanLab.Domain.Common;

namespace ZabanLab.Domain.Modules.Datasets;

/// <summary>
/// Immutable result of one validation run bound to one version content revision.
/// </summary>
public sealed class DatasetValidationRun : Entity
{
    public const int StoredIssueLimit = 500;

    private DatasetValidationRun()
    {
    }

    private DatasetValidationRun(
        Guid datasetVersionId,
        int runNumber,
        int contentRevision,
        int documentCount,
        int assetCount,
        long totalCharacterCount,
        int errorCount,
        int warningCount,
        DateTimeOffset runAtUtc,
        Guid runByUserId)
    {
        DatasetVersionId = datasetVersionId;
        RunNumber = runNumber;
        ContentRevision = contentRevision;
        DocumentCount = documentCount;
        AssetCount = assetCount;
        TotalCharacterCount = totalCharacterCount;
        ErrorCount = errorCount;
        WarningCount = warningCount;
        IsTruncated = (long)errorCount + warningCount > StoredIssueLimit;
        Status = errorCount > 0 ? ValidationRunStatus.Failed : ValidationRunStatus.Passed;
        RunAtUtc = runAtUtc;
        RunByUserId = runByUserId;
    }

    public Guid DatasetVersionId { get; private set; }

    /// <summary>
    /// Monotonic run number per dataset version. The highest value is the latest run.
    /// </summary>
    public int RunNumber { get; private set; }

    public ValidationRunStatus Status { get; private set; }

    public int ContentRevision { get; private set; }

    public int DocumentCount { get; private set; }

    public int AssetCount { get; private set; }

    public long TotalCharacterCount { get; private set; }

    public int ErrorCount { get; private set; }

    public int WarningCount { get; private set; }

    public bool IsTruncated { get; private set; }

    public DateTimeOffset RunAtUtc { get; private set; }

    public Guid RunByUserId { get; private set; }

    public static DatasetValidationRun Create(
        Guid datasetVersionId,
        int runNumber,
        int contentRevision,
        int documentCount,
        int assetCount,
        long totalCharacterCount,
        int errorCount,
        int warningCount,
        DateTimeOffset runAtUtc,
        Guid runByUserId)
    {
        if (datasetVersionId == Guid.Empty)
        {
            throw new DomainValidationException("A validation run must belong to a dataset version.");
        }

        if (runNumber < 1)
        {
            throw new DomainValidationException("A validation run number must be at least 1.");
        }

        if (contentRevision < 1)
        {
            throw new DomainValidationException("A validated content revision must be at least 1.");
        }

        if (documentCount < 0)
        {
            throw new DomainValidationException("A document count cannot be negative.");
        }

        if (assetCount < 0)
        {
            throw new DomainValidationException("An asset count cannot be negative.");
        }

        if (totalCharacterCount < 0)
        {
            throw new DomainValidationException("A total character count cannot be negative.");
        }

        if (errorCount < 0)
        {
            throw new DomainValidationException("An error count cannot be negative.");
        }

        if (warningCount < 0)
        {
            throw new DomainValidationException("A warning count cannot be negative.");
        }

        if (runByUserId == Guid.Empty)
        {
            throw new DomainValidationException("A validation run must have a user.");
        }

        return new DatasetValidationRun(
            datasetVersionId,
            runNumber,
            contentRevision,
            documentCount,
            assetCount,
            totalCharacterCount,
            errorCount,
            warningCount,
            runAtUtc,
            runByUserId);
    }
}
