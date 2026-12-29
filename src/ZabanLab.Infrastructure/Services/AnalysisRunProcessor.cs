using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Models.Ai;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.TextAnalysis.Contracts;
using ZabanLab.Domain.Common;
using ZabanLab.Domain.Modules.Datasets;
using ZabanLab.Domain.Modules.TextAnalysis;
using ZabanLab.Infrastructure.Options;

namespace ZabanLab.Infrastructure.Services;

/// <summary>
/// Processes one claimed analysis run with bounded document chunks.
/// It never holds a database transaction open during an HTTP call: documents are read
/// in short queries, the NLP call runs outside a transaction, and each result is persisted
/// in a new short transaction that also renews the lease.
/// </summary>
public sealed class AnalysisRunProcessor
{
    private const string InputChangedMessage =
        "The dataset version content no longer matches the analysis input.";
    private const string LegacySnapshotMessage =
        "The input snapshot of this legacy analysis run cannot be reconstructed safely.";
    private const string ExternalServiceMessage = "The AI service is unavailable.";
    private const string ContractMismatchMessage =
        "The AI service returned an unexpected pipeline or configuration.";
    private const string InvalidConfigurationMessage = "The stored analysis configuration is invalid.";
    private const string InvalidMetadataMessage = "The analysis run processing metadata is inconsistent.";
    private const string ResultIntegrityMessage = "The analysis results are inconsistent.";
    private const string DocumentFailureMessage = "The document could not be analyzed.";
    private const string ProcessingFailedMessage = "The analysis could not be completed.";

    private readonly IAnalysisRunRepository _runs;
    private readonly IAnalysisDocumentResultRepository _results;
    private readonly IDatasetDocumentRepository _documents;
    private readonly IDatasetVersionRepository _versions;
    private readonly IPersianNlpClient _nlpClient;
    private readonly AnalysisWorkerOptions _options;
    private readonly ILogger<AnalysisRunProcessor> _logger;

    public AnalysisRunProcessor(
        IAnalysisRunRepository runs,
        IAnalysisDocumentResultRepository results,
        IDatasetDocumentRepository documents,
        IDatasetVersionRepository versions,
        IPersianNlpClient nlpClient,
        IOptions<AnalysisWorkerOptions> options,
        ILogger<AnalysisRunProcessor> logger)
    {
        _runs = runs;
        _results = results;
        _documents = documents;
        _versions = versions;
        _nlpClient = nlpClient;
        _options = options.Value;
        _logger = logger;
        WorkerId = ResolveWorkerId(_options.WorkerId);
    }

    public string WorkerId { get; }

    /// <summary>
    /// Claims and processes one eligible run. Returns false when no run is eligible.
    /// </summary>
    public async Task<bool> ProcessNextAsync(CancellationToken cancellationToken)
    {
        var leaseDuration = TimeSpan.FromSeconds(Math.Max(5, _options.LeaseSeconds));
        var run = await _runs.TryClaimNextAsync(
            WorkerId,
            leaseDuration,
            cancellationToken);

        if (run is null)
        {
            return false;
        }

        var claimed = new ClaimedRun(
            run.Id,
            run.DatasetId,
            run.DatasetVersionId,
            run.DatasetVersionNumber,
            run.ContentRevision,
            run.InputCount,
            run.LeaseGeneration,
            run.ConfigurationSnapshot,
            run.ConfigurationHash,
            run.PipelineVersion,
            run.ServiceVersion,
            run.PythonConfigurationHash,
            run.TokenizerImplementation,
            run.TokenizerVersion,
            run.TokenizerAdapterVersion);

        _logger.LogInformation(
            "Claimed analysis run {AnalysisRunId} for dataset version {DatasetVersionId} with {InputCount} document(s). Attempt {AttemptCount}.",
            claimed.RunId,
            claimed.DatasetVersionId,
            claimed.InputCount,
            run.AttemptCount);

        try
        {
            await ProcessRunAsync(claimed, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await TryReleaseLeaseAsync(claimed.RunId, claimed.LeaseToken);
            throw;
        }
        catch (AnalysisIntegrityException exception)
        {
            _logger.LogWarning(
                exception,
                "Analysis run {AnalysisRunId} stopped because the published input snapshot changed.",
                claimed.RunId);
            await FailAsync(
                claimed.RunId,
                claimed.LeaseToken,
                AnalysisFailureCodes.InputChanged,
                InputChangedMessage,
                cancellationToken);
        }
        catch (AnalysisResultIntegrityException exception)
        {
            _logger.LogWarning(
                exception,
                "Analysis run {AnalysisRunId} stopped because persisted results are inconsistent.",
                claimed.RunId);
            await FailAsync(
                claimed.RunId,
                claimed.LeaseToken,
                AnalysisFailureCodes.ResultIntegrityFailed,
                ResultIntegrityMessage,
                cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogError(
                exception,
                "Analysis run {AnalysisRunId} failed unexpectedly.",
                claimed.RunId);
            await FailAsync(
                claimed.RunId,
                claimed.LeaseToken,
                AnalysisFailureCodes.ProcessingFailed,
                ProcessingFailedMessage,
                cancellationToken);
        }

        return true;
    }

    private async Task ProcessRunAsync(
        ClaimedRun run,
        CancellationToken cancellationToken)
    {
        var normalization = AnalysisConfiguration.TryReadNormalization(
            run.ConfigurationSnapshot,
            run.ConfigurationHash);

        if (normalization is null)
        {
            await FailAsync(
                run.RunId,
                run.LeaseToken,
                AnalysisFailureCodes.InvalidConfiguration,
                InvalidConfigurationMessage,
                cancellationToken);
            return;
        }

        if (run.HasAnyMetadata && !run.HasCompleteMetadata)
        {
            await FailAsync(
                run.RunId,
                run.LeaseToken,
                AnalysisFailureCodes.InvalidMetadata,
                InvalidMetadataMessage,
                cancellationToken);
            return;
        }

        var inputs = await _runs.GetInputDocumentsAsync(run.RunId, cancellationToken);

        if (inputs.Count == 0 && run.InputCount > 0)
        {
            inputs = await TryReconstructLegacySnapshotAsync(run, cancellationToken);

            if (inputs is null)
            {
                _logger.LogWarning(
                    "Analysis run {AnalysisRunId} has no input snapshot rows and the legacy snapshot cannot be reconstructed.",
                    run.RunId);
                await FailAsync(
                    run.RunId,
                    run.LeaseToken,
                    AnalysisFailureCodes.LegacySnapshotUnavailable,
                    LegacySnapshotMessage,
                    cancellationToken);
                return;
            }

            var backfilled = await _runs.BackfillInputSnapshotAsync(
                run.RunId,
                WorkerId,
                run.LeaseToken,
                inputs,
                cancellationToken);

            if (!backfilled)
            {
                _logger.LogWarning(
                    "Analysis run {AnalysisRunId} lease was lost before its legacy input snapshot was backfilled.",
                    run.RunId);
                return;
            }
        }

        ValidateInputSnapshotRows(run, inputs);
        await ValidateCurrentInputAsync(run, inputs, cancellationToken);

        var metadata = run.HasCompleteMetadata ? run.ToMetadata() : null;

        var chunkSize = Math.Clamp(_options.ChunkSize, 1, 100);
        var processedDocuments = 0;

        while (processedDocuments < run.InputCount)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var page = (processedDocuments / chunkSize) + 1;
            var (documents, totalCount) = await _documents.ListAsync(
                run.DatasetVersionId,
                page,
                chunkSize,
                search: null,
                cancellationToken);

            if (totalCount != run.InputCount || documents.Count == 0)
            {
                throw new AnalysisIntegrityException(
                    "The dataset version no longer matches the analysis input snapshot.");
            }

            foreach (var document in documents)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var expectedInput = inputs[processedDocuments];

                if (expectedInput.DatasetDocumentId != document.Id ||
                    !string.Equals(expectedInput.TextHash, document.TextHash, StringComparison.Ordinal))
                {
                    throw new AnalysisIntegrityException(
                        "The dataset version content no longer matches the analysis input snapshot.");
                }

                var documentOrder = expectedInput.DocumentOrder;

                var existing = await _results.GetAsync(run.RunId, document.Id, cancellationToken);

                if (existing is not null)
                {
                    if (existing.DocumentOrder != documentOrder)
                    {
                        throw new AnalysisResultIntegrityException(
                            "A stored document result order does not match the analysis input snapshot.");
                    }

                    if (!string.Equals(existing.TextHash, document.TextHash, StringComparison.Ordinal))
                    {
                        throw new AnalysisIntegrityException(
                            "A stored document result does not match the published document hash.");
                    }

                    if (existing.Status == AnalysisDocumentStatus.Completed)
                    {
                        processedDocuments++;
                        continue;
                    }
                }

                PersianProcessResult response;

                try
                {
                    response = await _nlpClient.ProcessAsync(
                        new PersianTextRequest(document.Text, normalization),
                        cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (ExternalServiceException)
                {
                    _logger.LogWarning(
                        "The AI service failed for document {DocumentId} of analysis run {AnalysisRunId}.",
                        document.Id,
                        run.RunId);

                    var failedResult = AnalysisDocumentResult.CreateFailed(
                        run.RunId,
                        document.Id,
                        document.ExternalId,
                        document.TextHash,
                        documentOrder,
                        AnalysisFailureCodes.DocumentProcessingFailed,
                        DocumentFailureMessage);

                    var saved = await _runs.SaveDocumentResultAsync(
                        run.RunId,
                        WorkerId,
                        run.LeaseToken,
                        failedResult,
                        TimeSpan.FromSeconds(Math.Max(5, _options.LeaseSeconds)),
                        cancellationToken);

                    if (saved is null)
                    {
                        _logger.LogWarning(
                            "Analysis run {AnalysisRunId} lease was lost while saving document {DocumentId}.",
                            run.RunId,
                            document.Id);
                        return;
                    }

                    await FailAsync(
                        run.RunId,
                        run.LeaseToken,
                        AnalysisFailureCodes.ExternalServiceFailed,
                        ExternalServiceMessage,
                        cancellationToken);
                    return;
                }

                if (!TryValidateResponse(
                        response,
                        normalization,
                        metadata,
                        document.Text,
                        out var responseMetadata,
                        out var mismatchReason))
                {
                    _logger.LogWarning(
                        "The AI service contract changed during analysis run {AnalysisRunId}: {Reason}",
                        run.RunId,
                        mismatchReason);

                    await FailAsync(
                        run.RunId,
                        run.LeaseToken,
                        AnalysisFailureCodes.ContractMismatch,
                        ContractMismatchMessage,
                        cancellationToken);
                    return;
                }

                if (metadata is null)
                {
                    var recorded = await _runs.RecordPipelineMetadataAsync(
                        run.RunId,
                        WorkerId,
                        run.LeaseToken,
                        responseMetadata!,
                        cancellationToken);

                    if (!recorded)
                    {
                        _logger.LogWarning(
                            "Analysis run {AnalysisRunId} lease was lost before metadata was recorded.",
                            run.RunId);
                        return;
                    }

                    metadata = responseMetadata;
                }

                AnalysisDocumentResult result;

                try
                {
                    result = AnalysisDocumentResult.CreateCompleted(
                        run.RunId,
                        document.Id,
                        document.ExternalId,
                        document.TextHash,
                        documentOrder,
                        response.Statistics.ToMetrics());
                }
                catch (DomainValidationException)
                {
                    _logger.LogWarning(
                        "The AI service returned invalid statistics for document {DocumentId} of analysis run {AnalysisRunId}.",
                        document.Id,
                        run.RunId);

                    await FailAsync(
                        run.RunId,
                        run.LeaseToken,
                        AnalysisFailureCodes.ContractMismatch,
                        ContractMismatchMessage,
                        cancellationToken);
                    return;
                }

                var progress = await _runs.SaveDocumentResultAsync(
                    run.RunId,
                    WorkerId,
                    run.LeaseToken,
                    result,
                    TimeSpan.FromSeconds(Math.Max(5, _options.LeaseSeconds)),
                    cancellationToken);

                if (progress is null)
                {
                    _logger.LogWarning(
                        "Analysis run {AnalysisRunId} lease was lost while saving document {DocumentId}.",
                        run.RunId,
                        document.Id);
                    return;
                }

                processedDocuments++;
            }
        }

        if (metadata is null)
        {
            await FailAsync(
                run.RunId,
                run.LeaseToken,
                AnalysisFailureCodes.InvalidMetadata,
                InvalidMetadataMessage,
                cancellationToken);
            return;
        }

        await ValidateCurrentInputAsync(run, inputs, cancellationToken);

        var identities = await _results.GetIdentitiesAsync(run.RunId, cancellationToken);

        if (identities.Count != run.InputCount || inputs.Count != run.InputCount)
        {
            throw new AnalysisResultIntegrityException(
                "The analysis run does not have exactly one result per input document.");
        }

        for (var index = 0; index < inputs.Count; index++)
        {
            var input = inputs[index];
            var identity = identities[index];

            if (identity.DocumentId != input.DatasetDocumentId ||
                identity.DocumentOrder != input.DocumentOrder ||
                !string.Equals(identity.TextHash, input.TextHash, StringComparison.Ordinal) ||
                identity.Status != AnalysisDocumentStatus.Completed)
            {
                throw new AnalysisResultIntegrityException(
                    "A document result does not match the analysis input snapshot.");
            }
        }

        var aggregates = await _results.GetAggregatesAsync(run.RunId, cancellationToken);

        if (aggregates.FailedDocumentCount != 0 || aggregates.CompletedDocumentCount != run.InputCount)
        {
            throw new AnalysisResultIntegrityException(
                "The analysis run does not have a complete set of completed results.");
        }

        var tokenizer = new PersianTokenizerMetadata(
            metadata.TokenizerImplementation,
            metadata.TokenizerVersion,
            metadata.TokenizerAdapterVersion);

        var summary = aggregates.ToOutputSummary(
            run.InputCount,
            metadata.PipelineVersion,
            metadata.ServiceVersion,
            metadata.PythonConfigurationHash,
            tokenizer);

        var completed = await _runs.CompleteAsync(
            run.RunId,
            WorkerId,
            run.LeaseToken,
            metadata.PipelineVersion,
            metadata.ServiceVersion,
            AnalysisJson.Serialize(summary),
            AnalysisSummarySchema.Version,
            cancellationToken);

        if (!completed)
        {
            _logger.LogWarning(
                "Analysis run {AnalysisRunId} lease was lost before completion.",
                run.RunId);
            return;
        }

        _logger.LogInformation(
            "Completed analysis run {AnalysisRunId} with {DocumentCount} document(s).",
            run.RunId,
            run.InputCount);
    }

    private static void ValidateInputSnapshotRows(
        ClaimedRun run,
        IReadOnlyList<AnalysisRunInputDocument> inputs)
    {
        if (inputs.Count != run.InputCount)
        {
            throw new AnalysisIntegrityException(
                "The analysis input snapshot does not match the input count.");
        }

        var documentIds = new HashSet<Guid>();

        for (var index = 0; index < inputs.Count; index++)
        {
            var input = inputs[index];

            if (input.AnalysisRunId != run.RunId ||
                input.DocumentOrder != index + 1 ||
                input.TextHash.Length != AnalysisRunInputDocument.TextHashLength ||
                !documentIds.Add(input.DatasetDocumentId))
            {
                throw new AnalysisIntegrityException(
                    "The analysis input snapshot is not a contiguous ordered document list.");
            }
        }
    }

    private async Task ValidateCurrentInputAsync(
        ClaimedRun run,
        IReadOnlyList<AnalysisRunInputDocument> inputs,
        CancellationToken cancellationToken)
    {
        var version = await _versions.GetByNumberAsync(
            run.DatasetId,
            run.DatasetVersionNumber,
            cancellationToken);

        if (version is null ||
            version.Id != run.DatasetVersionId ||
            version.Status != DatasetVersionStatus.Published ||
            version.ContentRevision != run.ContentRevision)
        {
            throw new AnalysisIntegrityException(
                "The dataset version no longer matches the analysis input snapshot.");
        }

        var current = await _documents.ListSnapshotsAsync(run.DatasetVersionId, cancellationToken);

        if (current.Count != inputs.Count)
        {
            throw new AnalysisIntegrityException(
                "The dataset version document count no longer matches the analysis input snapshot.");
        }

        for (var index = 0; index < inputs.Count; index++)
        {
            var input = inputs[index];
            var snapshot = current[index];

            if (snapshot.DocumentId != input.DatasetDocumentId ||
                !string.Equals(snapshot.TextHash, input.TextHash, StringComparison.Ordinal))
            {
                throw new AnalysisIntegrityException(
                    "The dataset version content no longer matches the analysis input snapshot.");
            }
        }
    }

    private static bool TryValidateResponse(
        PersianProcessResult? response,
        PersianNlpOptions requestedNormalization,
        AnalysisRunMetadata? persistedMetadata,
        string expectedOriginalText,
        out AnalysisRunMetadata? responseMetadata,
        out string reason)
    {
        responseMetadata = null;

        if (response is null ||
            string.IsNullOrWhiteSpace(response.PipelineVersion) ||
            string.IsNullOrWhiteSpace(response.ServiceVersion) ||
            string.IsNullOrWhiteSpace(response.ConfigurationHash) ||
            response.Statistics is null ||
            response.AppliedConfiguration?.Normalization is not { } appliedNormalization ||
            response.AppliedConfiguration.Tokenizer is not { } responseTokenizer ||
            string.IsNullOrWhiteSpace(responseTokenizer.Implementation) ||
            string.IsNullOrWhiteSpace(responseTokenizer.Version) ||
            string.IsNullOrWhiteSpace(responseTokenizer.AdapterVersion))
        {
            reason = "The response is missing required pipeline metadata.";
            return false;
        }

        if (!string.Equals(response.OriginalText, expectedOriginalText, StringComparison.Ordinal))
        {
            reason = "The response original text differs from the requested document text.";
            return false;
        }

        if (!AnalysisMetricsValidator.TryValidate(response, out reason))
        {
            return false;
        }

        if (!string.Equals(appliedNormalization.WhitespaceMode, requestedNormalization.WhitespaceMode, StringComparison.Ordinal) ||
            !string.Equals(appliedNormalization.DigitPolicy, requestedNormalization.DigitPolicy, StringComparison.Ordinal) ||
            appliedNormalization.RemoveDiacritics != requestedNormalization.RemoveDiacritics ||
            appliedNormalization.RemoveTatweel != requestedNormalization.RemoveTatweel ||
            appliedNormalization.RemovePunctuation != requestedNormalization.RemovePunctuation ||
            appliedNormalization.RemoveStopWords != requestedNormalization.RemoveStopWords ||
            appliedNormalization.LowercaseEnglish != requestedNormalization.LowercaseEnglish)
        {
            reason = "The applied normalization configuration differs from the requested configuration.";
            return false;
        }

        var candidate = new AnalysisRunMetadata(
            response.PipelineVersion.Trim(),
            response.ServiceVersion.Trim(),
            response.ConfigurationHash.Trim(),
            responseTokenizer.Implementation.Trim(),
            responseTokenizer.Version.Trim(),
            responseTokenizer.AdapterVersion.Trim());

        if (persistedMetadata is not null && candidate != persistedMetadata)
        {
            reason = "The pipeline, configuration or tokenizer metadata changed during the run.";
            return false;
        }

        responseMetadata = candidate;
        reason = string.Empty;
        return true;
    }

    private async Task FailAsync(
        Guid runId,
        long leaseToken,
        string errorCode,
        string errorMessage,
        CancellationToken cancellationToken)
    {
        try
        {
            var failed = await _runs.FailAsync(
                runId,
                WorkerId,
                leaseToken,
                errorCode,
                errorMessage,
                cancellationToken);

            if (!failed)
            {
                _logger.LogWarning(
                    "Analysis run {AnalysisRunId} could not be marked failed because its lease changed.",
                    runId);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogError(
                exception,
                "Analysis run {AnalysisRunId} could not be marked failed. Its lease will expire for recovery.",
                runId);
        }
    }

    private async Task TryReleaseLeaseAsync(Guid runId, long leaseToken)
    {
        try
        {
            await _runs.ReleaseLeaseAsync(runId, WorkerId, leaseToken, CancellationToken.None);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(
                exception,
                "Analysis run {AnalysisRunId} lease could not be released during shutdown. It will expire for recovery.",
                runId);
        }
    }

    private static string ResolveWorkerId(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            var trimmed = configured.Trim();
            return trimmed.Length <= AnalysisRun.WorkerIdMaxLength
                ? trimmed
                : trimmed[..AnalysisRun.WorkerIdMaxLength];
        }

        var generated = $"{Environment.MachineName}-{Environment.ProcessId}-{Guid.NewGuid():N}";
        return generated.Length <= AnalysisRun.WorkerIdMaxLength
            ? generated
            : generated[..AnalysisRun.WorkerIdMaxLength];
    }

    private async Task<IReadOnlyList<AnalysisRunInputDocument>?> TryReconstructLegacySnapshotAsync(
        ClaimedRun run,
        CancellationToken cancellationToken)
    {
        try
        {
            var version = await _versions.GetByNumberAsync(
                run.DatasetId,
                run.DatasetVersionNumber,
                cancellationToken);

            if (version is null ||
                version.Id != run.DatasetVersionId ||
                version.Status != DatasetVersionStatus.Published ||
                version.ContentRevision != run.ContentRevision)
            {
                return null;
            }

            var snapshots = await _documents.ListSnapshotsAsync(run.DatasetVersionId, cancellationToken);

            if (snapshots.Count == 0 || snapshots.Count != run.InputCount)
            {
                return null;
            }

            var inputs = snapshots
                .Select((snapshot, index) => new AnalysisRunInputDocument(
                    run.RunId,
                    snapshot.DocumentId,
                    snapshot.TextHash,
                    index + 1))
                .ToArray();

            var storedIdentities = await _results.GetIdentitiesAsync(run.RunId, cancellationToken);

            foreach (var identity in storedIdentities)
            {
                var orderIndex = identity.DocumentOrder - 1;

                if (orderIndex < 0 ||
                    orderIndex >= inputs.Length ||
                    inputs[orderIndex].DatasetDocumentId != identity.DocumentId ||
                    !string.Equals(inputs[orderIndex].TextHash, identity.TextHash, StringComparison.Ordinal))
                {
                    return null;
                }
            }

            return inputs;
        }
        catch (DomainValidationException)
        {
            return null;
        }
    }

    private sealed record ClaimedRun(
        Guid RunId,
        Guid DatasetId,
        Guid DatasetVersionId,
        int DatasetVersionNumber,
        int ContentRevision,
        int InputCount,
        long LeaseToken,
        string ConfigurationSnapshot,
        string ConfigurationHash,
        string? PipelineVersion,
        string? ServiceVersion,
        string? PythonConfigurationHash,
        string? TokenizerImplementation,
        string? TokenizerVersion,
        string? TokenizerAdapterVersion)
    {
        public bool HasAnyMetadata =>
            PipelineVersion is not null ||
            ServiceVersion is not null ||
            PythonConfigurationHash is not null ||
            TokenizerImplementation is not null ||
            TokenizerVersion is not null ||
            TokenizerAdapterVersion is not null;

        public bool HasCompleteMetadata =>
            PipelineVersion is not null &&
            ServiceVersion is not null &&
            PythonConfigurationHash is not null &&
            TokenizerImplementation is not null &&
            TokenizerVersion is not null &&
            TokenizerAdapterVersion is not null;

        public AnalysisRunMetadata ToMetadata() =>
            new(
                PipelineVersion!,
                ServiceVersion!,
                PythonConfigurationHash!,
                TokenizerImplementation!,
                TokenizerVersion!,
                TokenizerAdapterVersion!);
    }
}
