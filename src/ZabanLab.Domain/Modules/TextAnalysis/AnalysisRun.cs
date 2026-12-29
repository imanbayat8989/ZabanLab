using ZabanLab.Domain.Common;

namespace ZabanLab.Domain.Modules.TextAnalysis;

/// <summary>
/// Durable record of one analysis request for one published dataset version.
/// Lifecycle: Pending -> Processing -> Completed | Failed. Completed and Failed are terminal.
/// A Processing run holds a worker lease for crash recovery.
/// </summary>
public sealed class AnalysisRun : AuditableEntity
{
    public const int PipelineVersionMaxLength = 40;
    public const int ServiceVersionMaxLength = 40;
    public const int PythonConfigurationHashMaxLength = 128;
    public const int TokenizerMetadataMaxLength = 100;
    public const int ConfigurationHashLength = 64;
    public const int ConfigurationSnapshotMaxLength = 10000;
    public const int OutputSummaryMaxLength = 1000000;
    public const int SummarySchemaVersionMaxLength = 20;
    public const int ErrorCodeMaxLength = 64;
    public const int ErrorMessageMaxLength = 500;
    public const int WorkerIdMaxLength = 100;

    private AnalysisRun()
    {
    }

    private AnalysisRun(
        Guid projectId,
        Guid datasetId,
        Guid datasetVersionId,
        int datasetVersionNumber,
        int contentRevision,
        AnalysisType analysisType,
        string configurationSnapshot,
        string configurationHash,
        int inputCount,
        Guid requestedByUserId)
    {
        ProjectId = projectId;
        DatasetId = datasetId;
        DatasetVersionId = datasetVersionId;
        DatasetVersionNumber = datasetVersionNumber;
        ContentRevision = contentRevision;
        AnalysisType = analysisType;
        ConfigurationSnapshot = configurationSnapshot;
        ConfigurationHash = configurationHash;
        InputCount = inputCount;
        RequestedByUserId = requestedByUserId;
        Status = AnalysisStatus.Pending;
    }

    public Guid ProjectId { get; private set; }

    public Guid DatasetId { get; private set; }

    public Guid DatasetVersionId { get; private set; }

    public int DatasetVersionNumber { get; private set; }

    public int ContentRevision { get; private set; }

    public AnalysisType AnalysisType { get; private set; }

    public string? PipelineVersion { get; private set; }

    public string? ServiceVersion { get; private set; }

    /// <summary>
    /// Hash of the Python-resolved normalization configuration returned with the first response.
    /// It is distinct from the request ConfigurationHash and is stable for the whole run.
    /// </summary>
    public string? PythonConfigurationHash { get; private set; }

    public string? TokenizerImplementation { get; private set; }

    public string? TokenizerVersion { get; private set; }

    public string? TokenizerAdapterVersion { get; private set; }

    /// <summary>
    /// True when no processing metadata has been persisted yet.
    /// </summary>
    public bool HasAnyProcessingMetadata =>
        PipelineVersion is not null ||
        ServiceVersion is not null ||
        PythonConfigurationHash is not null ||
        TokenizerImplementation is not null ||
        TokenizerVersion is not null ||
        TokenizerAdapterVersion is not null;

    /// <summary>
    /// True when every persisted processing metadata field is present.
    /// </summary>
    public bool HasCompleteProcessingMetadata =>
        PipelineVersion is not null &&
        ServiceVersion is not null &&
        PythonConfigurationHash is not null &&
        TokenizerImplementation is not null &&
        TokenizerVersion is not null &&
        TokenizerAdapterVersion is not null;

    /// <summary>
    /// Canonical JSON of the resolved request options. The worker sends exactly this
    /// configuration to the Python service on every retry.
    /// </summary>
    public string ConfigurationSnapshot { get; private set; } = "{}";

    /// <summary>
    /// Lower-case SHA-256 of ConfigurationSnapshot. It identifies the requested configuration.
    /// </summary>
    public string ConfigurationHash { get; private set; } = string.Empty;

    public AnalysisStatus Status { get; private set; }

    public int InputCount { get; private set; }

    public int ProcessedCount { get; private set; }

    public int FailedCount { get; private set; }

    public string? OutputSummary { get; private set; }

    public string? SummarySchemaVersion { get; private set; }

    public Guid? RequestedByUserId { get; private set; }

    public string? ErrorCode { get; private set; }

    public string? ErrorMessage { get; private set; }

    public string? LockedBy { get; private set; }

    public DateTimeOffset? LockedUntilUtc { get; private set; }

    /// <summary>
    /// Monotonically increasing lease generation. Every claim or reclaim increments it,
    /// and every lease-sensitive repository operation must present the current value.
    /// </summary>
    public long LeaseGeneration { get; private set; }

    public int AttemptCount { get; private set; }

    public DateTimeOffset? StartedAtUtc { get; private set; }

    public DateTimeOffset? CompletedAtUtc { get; private set; }

    public DateTimeOffset? FailedAtUtc { get; private set; }

    public static AnalysisRun Create(
        Guid projectId,
        Guid datasetId,
        Guid datasetVersionId,
        int datasetVersionNumber,
        int contentRevision,
        AnalysisType analysisType,
        string configurationSnapshot,
        string configurationHash,
        int inputCount,
        Guid requestedByUserId)
    {
        if (projectId == Guid.Empty)
        {
            throw new DomainValidationException("An analysis run must belong to a project.");
        }

        if (datasetId == Guid.Empty)
        {
            throw new DomainValidationException("An analysis run must reference a dataset.");
        }

        if (datasetVersionId == Guid.Empty)
        {
            throw new DomainValidationException("An analysis run must reference a dataset version.");
        }

        if (datasetVersionNumber < 1)
        {
            throw new DomainValidationException("A dataset version number must be at least 1.");
        }

        if (contentRevision < 1)
        {
            throw new DomainValidationException("A dataset version content revision must be at least 1.");
        }

        if (!Enum.IsDefined(analysisType))
        {
            throw new DomainValidationException("Unknown analysis type.");
        }

        if (requestedByUserId == Guid.Empty)
        {
            throw new DomainValidationException("An analysis run must have a requesting user.");
        }

        if (inputCount < 1)
        {
            throw new DomainValidationException("An analysis run must contain at least one document.");
        }

        var normalizedSnapshot = NormalizeRequired(
            configurationSnapshot,
            ConfigurationSnapshotMaxLength,
            "configuration snapshot");

        var normalizedHash = NormalizeHash(configurationHash);

        return new AnalysisRun(
            projectId,
            datasetId,
            datasetVersionId,
            datasetVersionNumber,
            contentRevision,
            analysisType,
            normalizedSnapshot,
            normalizedHash,
            inputCount,
            requestedByUserId);
    }

    /// <summary>
    /// Claims a pending run and starts its lease.
    /// </summary>
    public void StartProcessing(string workerId, DateTimeOffset atUtc, DateTimeOffset leaseUntilUtc)
    {
        if (Status != AnalysisStatus.Pending)
        {
            throw new DomainException("Only a pending analysis run can start processing.");
        }

        var normalizedWorker = NormalizeWorker(workerId);
        ValidateLease(atUtc, leaseUntilUtc);

        Status = AnalysisStatus.Processing;
        StartedAtUtc = atUtc;
        FailedAtUtc = null;
        CompletedAtUtc = null;
        ErrorCode = null;
        ErrorMessage = null;
        LockedBy = normalizedWorker;
        LockedUntilUtc = leaseUntilUtc;
        LeaseGeneration = checked(LeaseGeneration + 1);
        AttemptCount = checked(AttemptCount + 1);
    }

    /// <summary>
    /// Takes over a processing run whose worker lease has expired. The first start time is kept.
    /// </summary>
    public void ReclaimExpiredLease(string workerId, DateTimeOffset atUtc, DateTimeOffset leaseUntilUtc)
    {
        if (Status != AnalysisStatus.Processing)
        {
            throw new DomainException("Only a processing analysis run can have its lease reclaimed.");
        }

        if (LockedUntilUtc is not null && LockedUntilUtc > atUtc)
        {
            throw new DomainException("The analysis run lease has not expired.");
        }

        var normalizedWorker = NormalizeWorker(workerId);
        ValidateLease(atUtc, leaseUntilUtc);

        LockedBy = normalizedWorker;
        LockedUntilUtc = leaseUntilUtc;
        LeaseGeneration = checked(LeaseGeneration + 1);
        AttemptCount = checked(AttemptCount + 1);
    }

    /// <summary>
    /// Extends the lease of the worker that owns the run. An expired lease cannot be renewed.
    /// </summary>
    public void RenewLease(string workerId, DateTimeOffset atUtc, DateTimeOffset leaseUntilUtc)
    {
        EnsureProcessingOwner(workerId, "lease");

        if (LockedUntilUtc is null || LockedUntilUtc <= atUtc)
        {
            throw new DomainException("The analysis run lease has expired and cannot be renewed.");
        }

        ValidateLease(atUtc, leaseUntilUtc);

        LockedUntilUtc = leaseUntilUtc;
    }

    /// <summary>
    /// Sets current counts from the authoritative persisted result rows. Counts may move in
    /// either direction when a retried document changes status; they only stay within bounds.
    /// </summary>
    public void UpdateProgress(string workerId, int processedCount, int failedCount)
    {
        EnsureProcessingOwner(workerId, "progress");

        if (processedCount < 0 || failedCount < 0)
        {
            throw new DomainValidationException("Analysis counters cannot be negative.");
        }

        if (processedCount + failedCount > InputCount)
        {
            throw new DomainValidationException("Analysis counters cannot exceed the input document count.");
        }

        ProcessedCount = processedCount;
        FailedCount = failedCount;
    }

    /// <summary>
    /// Persists the complete processing metadata once per run. Every value must be supplied
    /// together and can never change afterwards; partial persisted metadata is rejected.
    /// </summary>
    public void SetProcessingMetadata(
        string workerId,
        string pipelineVersion,
        string serviceVersion,
        string pythonConfigurationHash,
        string tokenizerImplementation,
        string tokenizerVersion,
        string tokenizerAdapterVersion)
    {
        EnsureProcessingOwner(workerId, "metadata");

        var normalizedPipeline = NormalizeRequired(
            pipelineVersion,
            PipelineVersionMaxLength,
            "pipeline version");
        var normalizedService = NormalizeRequired(
            serviceVersion,
            ServiceVersionMaxLength,
            "service version");
        var normalizedPythonHash = NormalizeRequired(
            pythonConfigurationHash,
            PythonConfigurationHashMaxLength,
            "Python configuration hash");
        var normalizedTokenizerImplementation = NormalizeRequired(
            tokenizerImplementation,
            TokenizerMetadataMaxLength,
            "tokenizer implementation");
        var normalizedTokenizerVersion = NormalizeRequired(
            tokenizerVersion,
            TokenizerMetadataMaxLength,
            "tokenizer version");
        var normalizedTokenizerAdapterVersion = NormalizeRequired(
            tokenizerAdapterVersion,
            TokenizerMetadataMaxLength,
            "tokenizer adapter version");

        if (HasAnyProcessingMetadata)
        {
            if (!HasCompleteProcessingMetadata)
            {
                throw new DomainException("The analysis run processing metadata is incomplete.");
            }

            if (!string.Equals(PipelineVersion, normalizedPipeline, StringComparison.Ordinal) ||
                !string.Equals(ServiceVersion, normalizedService, StringComparison.Ordinal) ||
                !string.Equals(PythonConfigurationHash, normalizedPythonHash, StringComparison.Ordinal) ||
                !string.Equals(TokenizerImplementation, normalizedTokenizerImplementation, StringComparison.Ordinal) ||
                !string.Equals(TokenizerVersion, normalizedTokenizerVersion, StringComparison.Ordinal) ||
                !string.Equals(TokenizerAdapterVersion, normalizedTokenizerAdapterVersion, StringComparison.Ordinal))
            {
                throw new DomainException("The analysis run processing metadata cannot change.");
            }

            return;
        }

        PipelineVersion = normalizedPipeline;
        ServiceVersion = normalizedService;
        PythonConfigurationHash = normalizedPythonHash;
        TokenizerImplementation = normalizedTokenizerImplementation;
        TokenizerVersion = normalizedTokenizerVersion;
        TokenizerAdapterVersion = normalizedTokenizerAdapterVersion;
    }

    /// <summary>
    /// Completes a run when every input document produced a completed result.
    /// </summary>
    public void Complete(
        string workerId,
        string pipelineVersion,
        string serviceVersion,
        string outputSummary,
        string summarySchemaVersion,
        DateTimeOffset atUtc)
    {
        EnsureProcessingOwner(workerId, "completed");

        if (!HasCompleteProcessingMetadata)
        {
            throw new DomainException(
                "An analysis run cannot be completed without complete processing metadata.");
        }

        var normalizedPipeline = NormalizeRequired(
            pipelineVersion,
            PipelineVersionMaxLength,
            "pipeline version");
        var normalizedService = NormalizeRequired(
            serviceVersion,
            ServiceVersionMaxLength,
            "service version");

        if (!string.Equals(PipelineVersion, normalizedPipeline, StringComparison.Ordinal) ||
            !string.Equals(ServiceVersion, normalizedService, StringComparison.Ordinal))
        {
            throw new DomainException("The analysis run processing metadata cannot change.");
        }

        if (FailedCount > 0)
        {
            throw new DomainException("An analysis run with failed documents cannot be completed.");
        }

        if (ProcessedCount + FailedCount != InputCount)
        {
            throw new DomainException("An analysis run can only be completed after every input document is processed.");
        }

        var normalizedSummary = NormalizeRequired(
            outputSummary,
            OutputSummaryMaxLength,
            "output summary");
        var normalizedSchema = NormalizeRequired(
            summarySchemaVersion,
            SummarySchemaVersionMaxLength,
            "summary schema version");

        Status = AnalysisStatus.Completed;
        OutputSummary = normalizedSummary;
        SummarySchemaVersion = normalizedSchema;
        CompletedAtUtc = atUtc;
        FailedAtUtc = null;
        ErrorCode = null;
        ErrorMessage = null;
        LockedBy = null;
        LockedUntilUtc = null;
    }

    /// <summary>
    /// Marks a processing run failed with a stable code and a safe message.
    /// Metadata, results and counters stay for diagnosis and safe recovery.
    /// </summary>
    public void Fail(string workerId, string errorCode, string errorMessage, DateTimeOffset atUtc)
    {
        EnsureProcessingOwner(workerId, "failed");

        ErrorCode = NormalizeRequired(errorCode, ErrorCodeMaxLength, "error code");
        ErrorMessage = NormalizeRequired(errorMessage, ErrorMessageMaxLength, "error message");
        Status = AnalysisStatus.Failed;
        FailedAtUtc = atUtc;
        CompletedAtUtc = null;
        LockedBy = null;
        LockedUntilUtc = null;
    }

    /// <summary>
    /// Releases the lease during graceful shutdown so another worker can claim the run at once.
    /// The run returns to Pending; stored metadata, results and counters stay for idempotent reprocessing.
    /// </summary>
    public void ReleaseLease(string workerId)
    {
        EnsureProcessingOwner(workerId, "released");

        Status = AnalysisStatus.Pending;
        StartedAtUtc = null;
        LockedBy = null;
        LockedUntilUtc = null;
    }

    private void EnsureProcessingOwner(string workerId, string action)
    {
        if (Status != AnalysisStatus.Processing)
        {
            throw new DomainException($"Only a processing analysis run can be {action}.");
        }

        if (string.IsNullOrWhiteSpace(workerId) ||
            !string.Equals(LockedBy, workerId.Trim(), StringComparison.Ordinal))
        {
            throw new DomainException("The analysis run lease is held by another worker.");
        }
    }

    private static string NormalizeWorker(string workerId)
    {
        var trimmed = workerId?.Trim() ?? string.Empty;

        if (trimmed.Length == 0)
        {
            throw new DomainValidationException("A worker identifier is required.");
        }

        if (trimmed.Length > WorkerIdMaxLength)
        {
            throw new DomainValidationException(
                $"A worker identifier cannot be longer than {WorkerIdMaxLength} characters.");
        }

        return trimmed;
    }

    private static void ValidateLease(DateTimeOffset atUtc, DateTimeOffset leaseUntilUtc)
    {
        if (leaseUntilUtc <= atUtc)
        {
            throw new DomainValidationException("A lease must end after the current time.");
        }
    }

    private static string NormalizeHash(string value)
    {
        var trimmed = value?.Trim() ?? string.Empty;

        if (trimmed.Length != ConfigurationHashLength ||
            !trimmed.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f'))
        {
            throw new DomainValidationException(
                $"A configuration hash must be {ConfigurationHashLength} lower-case hexadecimal characters.");
        }

        return trimmed;
    }

    private static string NormalizeRequired(string? value, int maxLength, string fieldName)
    {
        var trimmed = value?.Trim() ?? string.Empty;

        if (trimmed.Length == 0)
        {
            throw new DomainValidationException($"An analysis run {fieldName} is required.");
        }

        if (trimmed.Length > maxLength)
        {
            throw new DomainValidationException(
                $"An analysis run {fieldName} cannot be longer than {maxLength} characters.");
        }

        return trimmed;
    }
}
