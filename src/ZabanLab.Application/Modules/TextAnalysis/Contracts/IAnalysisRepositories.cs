using ZabanLab.Domain.Modules.TextAnalysis;

namespace ZabanLab.Application.Modules.TextAnalysis.Contracts;

/// <summary>
/// Worker counters after a document result was persisted.
/// </summary>
public sealed record AnalysisRunProgress(int ProcessedCount, int FailedCount);

/// <summary>
/// Complete processing metadata returned by the Python service and persisted once per run.
/// </summary>
public sealed record AnalysisRunMetadata(
    string PipelineVersion,
    string ServiceVersion,
    string PythonConfigurationHash,
    string TokenizerImplementation,
    string TokenizerVersion,
    string TokenizerAdapterVersion);

/// <summary>
/// Persistence contract for analysis runs, including the PostgreSQL lease operations of the worker.
/// Worker operations use PostgreSQL time and row locks; no application timestamp is trusted.
/// </summary>
public interface IAnalysisRunRepository
{
    Task AddAsync(
        AnalysisRun run,
        IReadOnlyList<AnalysisRunInputDocument> inputs,
        CancellationToken cancellationToken = default);

    Task<AnalysisRun?> GetByIdAsync(
        Guid datasetVersionId,
        Guid runId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AnalysisRunInputDocument>> GetInputDocumentsAsync(
        Guid runId,
        CancellationToken cancellationToken = default);

    Task<bool> HasActiveRunAsync(
        Guid datasetVersionId,
        AnalysisType analysisType,
        string configurationHash,
        CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<AnalysisRunSummaryDto> Items, int TotalCount)> ListByVersionAsync(
        Guid datasetVersionId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically claims the oldest Pending run or Processing run with an expired lease.
    /// Returns null when no run is eligible. The returned run carries the new lease generation.
    /// </summary>
    Task<AnalysisRun?> TryClaimNextAsync(
        string workerId,
        TimeSpan leaseDuration,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically backfills the input snapshot of a legacy Pending or Processing run whose
    /// snapshot rows predate the input snapshot table. The caller must pass deterministic,
    /// validated rows derived from the immutable published dataset version.
    /// Returns false when the worker no longer holds the active lease generation.
    /// </summary>
    Task<bool> BackfillInputSnapshotAsync(
        Guid runId,
        string workerId,
        long leaseToken,
        IReadOnlyList<AnalysisRunInputDocument> inputs,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Upserts one document result and updates run counters and lease in one short transaction.
    /// Returns null when the worker no longer holds the active lease generation.
    /// Throws <see cref="ZabanLab.Application.Common.Exceptions.AnalysisIntegrityException"/>
    /// when the source snapshot changed and
    /// <see cref="ZabanLab.Application.Common.Exceptions.AnalysisResultIntegrityException"/>
    /// when the result row is inconsistent with the input snapshot.
    /// </summary>
    Task<AnalysisRunProgress?> SaveDocumentResultAsync(
        Guid runId,
        string workerId,
        long leaseToken,
        AnalysisDocumentResult result,
        TimeSpan leaseDuration,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Persists the complete processing metadata under the active lease generation.
    /// Returns false when the worker no longer holds an active lease generation.
    /// </summary>
    Task<bool> RecordPipelineMetadataAsync(
        Guid runId,
        string workerId,
        long leaseToken,
        AnalysisRunMetadata metadata,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Completes the run after re-validating the input snapshot and the authoritative result rows.
    /// Returns false when the worker no longer holds an active lease generation.
    /// </summary>
    Task<bool> CompleteAsync(
        Guid runId,
        string workerId,
        long leaseToken,
        string pipelineVersion,
        string serviceVersion,
        string outputSummary,
        string summarySchemaVersion,
        CancellationToken cancellationToken = default);

    Task<bool> FailAsync(
        Guid runId,
        string workerId,
        long leaseToken,
        string errorCode,
        string errorMessage,
        CancellationToken cancellationToken = default);

    Task<bool> ReleaseLeaseAsync(
        Guid runId,
        string workerId,
        long leaseToken,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Lightweight identity of one persisted document result, used for integrity checks.
/// </summary>
public sealed record AnalysisDocumentResultIdentity(
    Guid DocumentId,
    string TextHash,
    int DocumentOrder,
    AnalysisDocumentStatus Status);

/// <summary>
/// Persistence contract for per-document analysis summaries.
/// </summary>
public interface IAnalysisDocumentResultRepository
{
    Task<AnalysisDocumentResult?> GetAsync(
        Guid runId,
        Guid documentId,
        CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<AnalysisDocumentResult> Items, int TotalCount)> ListAsync(
        Guid runId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AnalysisDocumentResultIdentity>> GetIdentitiesAsync(
        Guid runId,
        CancellationToken cancellationToken = default);

    Task<AnalysisResultAggregates> GetAggregatesAsync(
        Guid runId,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Aggregated metric sums of all persisted document results of one run.
/// </summary>
public sealed record AnalysisResultAggregates(
    int CompletedDocumentCount,
    int FailedDocumentCount,
    long TotalRawCharacters,
    long TotalRawCharactersWithoutWhitespace,
    long TotalRawUtf8Bytes,
    long TotalNormalizedCharacters,
    long TotalNormalizedCharactersWithoutWhitespace,
    long TotalNormalizedUtf8Bytes,
    long TotalLines,
    long TotalSentences,
    long TotalTokens,
    long TotalWordTokens,
    long TotalPunctuationTokens,
    long TotalNumberTokens,
    long TotalUrlTokens,
    long TotalEmailTokens,
    long TotalMentionTokens,
    long TotalHashtagTokens,
    long TotalEmojiTokens,
    long TotalSymbolTokens,
    long TotalZwnj,
    long TotalDigits)
{
    public static AnalysisResultAggregates Empty { get; } = new(
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
}
