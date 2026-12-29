using System.Text;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Models.Ai;
using ZabanLab.Application.Modules.TextAnalysis.Contracts;
using ZabanLab.Domain.Common;
using ZabanLab.Domain.Modules.Datasets;
using ZabanLab.Domain.Modules.TextAnalysis;
using ZabanLab.Infrastructure.Options;

namespace ZabanLab.UnitTests.TestDoubles;

internal sealed class AnalysisTestStore
{
    public List<AnalysisRun> Runs { get; } = [];

    public List<AnalysisDocumentResult> Results { get; } = [];

    public List<AnalysisRunInputDocument> Inputs { get; } = [];

    public InMemoryDatasetDocumentRepository? Documents { get; set; }

    public Guid? DatasetId { get; set; }

    public FixedClock Clock { get; set; } = FixedClock.Default;

    public AnalysisRun? FindRun(Guid runId) => Runs.FirstOrDefault(run => run.Id == runId);

    public void Stamp(AnalysisRun run)
    {
        run.ApplyCreationStamp(Clock.UtcNow, "test-user");
    }

    public AnalysisRun SeedRun(
        Guid datasetVersionId,
        int inputCount = 1,
        string? configurationSnapshot = null,
        AnalysisType analysisType = AnalysisType.TextPreprocessing)
    {
        var snapshot = configurationSnapshot ??
            AnalysisConfiguration.Create(new PersianNlpOptions()).Json;
        var run = AnalysisRun.Create(
            Guid.CreateVersion7(),
            DatasetId ?? Guid.CreateVersion7(),
            datasetVersionId,
            1,
            1,
            analysisType,
            snapshot,
            AnalysisConfiguration.ComputeHash(snapshot),
            inputCount,
            Guid.CreateVersion7());
        Stamp(run);
        Runs.Add(run);

        if (Documents is not null)
        {
            var ordered = Documents.Documents
                .Where(document => document.DatasetVersionId == datasetVersionId)
                .OrderBy(document => document.CreatedAtUtc)
                .ThenBy(document => document.Id)
                .Take(inputCount)
                .ToArray();
            var order = 1;

            foreach (var document in ordered)
            {
                Inputs.Add(new AnalysisRunInputDocument(
                    run.Id,
                    document.Id,
                    document.TextHash,
                    order++));
            }
        }

        return run;
    }
}

internal sealed class InMemoryAnalysisRunRepository : IAnalysisRunRepository
{
    private readonly AnalysisTestStore _store;

    public InMemoryAnalysisRunRepository(AnalysisTestStore store)
    {
        _store = store;
    }

    public Task AddAsync(
        AnalysisRun run,
        IReadOnlyList<AnalysisRunInputDocument> inputs,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(inputs);

        var activeDuplicate = _store.Runs.Any(existing =>
            existing.DatasetVersionId == run.DatasetVersionId &&
            existing.AnalysisType == run.AnalysisType &&
            existing.ConfigurationHash == run.ConfigurationHash &&
            existing.Status is AnalysisStatus.Pending or AnalysisStatus.Processing);

        if (activeDuplicate)
        {
            throw new ConflictException(
                "An active analysis run already exists for this dataset version and configuration.");
        }

        _store.Stamp(run);
        _store.Runs.Add(run);
        _store.Inputs.AddRange(inputs);
        return Task.CompletedTask;
    }

    public Task<AnalysisRun?> GetByIdAsync(
        Guid datasetVersionId,
        Guid runId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(_store.Runs.FirstOrDefault(run =>
            run.DatasetVersionId == datasetVersionId && run.Id == runId));

    public Task<IReadOnlyList<AnalysisRunInputDocument>> GetInputDocumentsAsync(
        Guid runId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<AnalysisRunInputDocument>>(_store.Inputs
            .Where(input => input.AnalysisRunId == runId)
            .OrderBy(input => input.DocumentOrder)
            .ToArray());

    public Task<bool> BackfillInputSnapshotAsync(
        Guid runId,
        string workerId,
        long leaseToken,
        IReadOnlyList<AnalysisRunInputDocument> inputs,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(inputs);

        var nowUtc = _store.Clock.UtcNow;
        var run = _store.FindRun(runId);

        if (run is null || !OwnsActiveLease(run, workerId, leaseToken, nowUtc))
        {
            return Task.FromResult(false);
        }

        var existing = _store.Inputs
            .Where(input => input.AnalysisRunId == runId)
            .OrderBy(input => input.DocumentOrder)
            .ToArray();

        if (existing.Length > 0)
        {
            if (existing.Length != inputs.Count)
            {
                throw new AnalysisIntegrityException(
                    "The stored analysis input snapshot does not match the expected snapshot.");
            }

            for (var index = 0; index < existing.Length; index++)
            {
                if (existing[index].DocumentOrder != inputs[index].DocumentOrder ||
                    existing[index].DatasetDocumentId != inputs[index].DatasetDocumentId ||
                    !string.Equals(existing[index].TextHash, inputs[index].TextHash, StringComparison.Ordinal))
                {
                    throw new AnalysisIntegrityException(
                        "The stored analysis input snapshot does not match the expected snapshot.");
                }
            }

            return Task.FromResult(true);
        }

        if (inputs.Count != run.InputCount)
        {
            throw new AnalysisIntegrityException(
                "The analysis input snapshot does not match the input count.");
        }

        var documentIds = new HashSet<Guid>();

        for (var index = 0; index < inputs.Count; index++)
        {
            var input = inputs[index];

            if (input.AnalysisRunId != runId ||
                input.DocumentOrder != index + 1 ||
                !documentIds.Add(input.DatasetDocumentId))
            {
                throw new AnalysisIntegrityException(
                    "The analysis input snapshot is not a contiguous ordered document list.");
            }
        }

        _store.Inputs.AddRange(inputs);
        return Task.FromResult(true);
    }

    public Task<bool> HasActiveRunAsync(
        Guid datasetVersionId,
        AnalysisType analysisType,
        string configurationHash,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(_store.Runs.Any(run =>
            run.DatasetVersionId == datasetVersionId &&
            run.AnalysisType == analysisType &&
            run.ConfigurationHash == configurationHash &&
            run.Status is AnalysisStatus.Pending or AnalysisStatus.Processing));

    public Task<(IReadOnlyList<AnalysisRunSummaryDto> Items, int TotalCount)> ListByVersionAsync(
        Guid datasetVersionId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var items = _store.Runs
            .Where(run => run.DatasetVersionId == datasetVersionId)
            .OrderByDescending(run => run.CreatedAtUtc)
            .ThenByDescending(run => run.Id)
            .ToArray();
        var pageItems = items
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(run => run.ToSummaryDto())
            .ToArray();

        return Task.FromResult(((IReadOnlyList<AnalysisRunSummaryDto>)pageItems, items.Length));
    }

    public Task<AnalysisRun?> TryClaimNextAsync(
        string workerId,
        TimeSpan leaseDuration,
        CancellationToken cancellationToken = default)
    {
        var nowUtc = _store.Clock.UtcNow;
        var run = _store.Runs
            .Where(candidate =>
                candidate.Status == AnalysisStatus.Pending ||
                (candidate.Status == AnalysisStatus.Processing &&
                 (candidate.LockedUntilUtc is null ||
                  candidate.LockedUntilUtc <= nowUtc)))
            .OrderBy(candidate => candidate.CreatedAtUtc)
            .ThenBy(candidate => candidate.Id)
            .FirstOrDefault();

        if (run is null)
        {
            return Task.FromResult<AnalysisRun?>(null);
        }

        var leaseUntil = nowUtc.Add(leaseDuration);

        if (run.Status == AnalysisStatus.Pending)
        {
            run.StartProcessing(workerId, nowUtc, leaseUntil);
        }
        else
        {
            run.ReclaimExpiredLease(workerId, nowUtc, leaseUntil);
        }

        return Task.FromResult<AnalysisRun?>(run);
    }

    public Task<AnalysisRunProgress?> SaveDocumentResultAsync(
        Guid runId,
        string workerId,
        long leaseToken,
        AnalysisDocumentResult result,
        TimeSpan leaseDuration,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(result);

        if (result.AnalysisRunId != runId)
        {
            throw new AnalysisIntegrityException(
                "The document result belongs to another analysis run.");
        }

        var nowUtc = _store.Clock.UtcNow;
        var run = _store.FindRun(runId);

        if (run is null || !OwnsActiveLease(run, workerId, leaseToken, nowUtc))
        {
            return Task.FromResult<AnalysisRunProgress?>(null);
        }

        var expectedInput = _store.Inputs.FirstOrDefault(input =>
            input.AnalysisRunId == runId &&
            input.DatasetDocumentId == result.DatasetDocumentId);

        if (expectedInput is null)
        {
            throw new AnalysisIntegrityException(
                "The document result is not part of the analysis input snapshot.");
        }

        if (expectedInput.DocumentOrder != result.DocumentOrder)
        {
            throw new AnalysisResultIntegrityException(
                "The document result order does not match the analysis input snapshot.");
        }

        if (!string.Equals(expectedInput.TextHash, result.TextHash, StringComparison.Ordinal))
        {
            throw new AnalysisIntegrityException(
                "The stored document result does not match the published document hash.");
        }

        var conflictingOrder = _store.Results.Any(candidate =>
            candidate.AnalysisRunId == runId &&
            candidate.DocumentOrder == result.DocumentOrder &&
            candidate.DatasetDocumentId != result.DatasetDocumentId);

        if (conflictingOrder)
        {
            throw new AnalysisResultIntegrityException(
                "The document result order conflicts with another stored result.");
        }

        var existing = _store.Results.FirstOrDefault(candidate =>
            candidate.AnalysisRunId == runId &&
            candidate.DatasetDocumentId == result.DatasetDocumentId);

        if (existing is null)
        {
            _store.Results.Add(result);
        }
        else
        {
            if (existing.DocumentOrder != result.DocumentOrder)
            {
                throw new AnalysisResultIntegrityException(
                    "The stored document result order cannot change.");
            }

            existing.ApplyFrom(result);
        }

        var completed = _store.Results.Count(candidate =>
            candidate.AnalysisRunId == runId &&
            candidate.Status == AnalysisDocumentStatus.Completed);
        var failed = _store.Results.Count(candidate =>
            candidate.AnalysisRunId == runId &&
            candidate.Status == AnalysisDocumentStatus.Failed);

        if (completed + failed > run.InputCount)
        {
            throw new AnalysisResultIntegrityException(
                "The persisted result count exceeds the analysis input count.");
        }

        run.UpdateProgress(workerId.Trim(), completed, failed);
        run.RenewLease(workerId.Trim(), nowUtc, nowUtc.Add(leaseDuration));

        return Task.FromResult<AnalysisRunProgress?>(new AnalysisRunProgress(completed, failed));
    }

    public Task<bool> RecordPipelineMetadataAsync(
        Guid runId,
        string workerId,
        long leaseToken,
        AnalysisRunMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(metadata);

        var nowUtc = _store.Clock.UtcNow;
        var run = _store.FindRun(runId);

        if (run is null || !OwnsActiveLease(run, workerId, leaseToken, nowUtc))
        {
            return Task.FromResult(false);
        }

        run.SetProcessingMetadata(
            workerId.Trim(),
            metadata.PipelineVersion,
            metadata.ServiceVersion,
            metadata.PythonConfigurationHash,
            metadata.TokenizerImplementation,
            metadata.TokenizerVersion,
            metadata.TokenizerAdapterVersion);
        return Task.FromResult(true);
    }

    public Task<bool> CompleteAsync(
        Guid runId,
        string workerId,
        long leaseToken,
        string pipelineVersion,
        string serviceVersion,
        string outputSummary,
        string summarySchemaVersion,
        CancellationToken cancellationToken = default)
    {
        var nowUtc = _store.Clock.UtcNow;
        var run = _store.FindRun(runId);

        if (run is null || !OwnsActiveLease(run, workerId, leaseToken, nowUtc))
        {
            return Task.FromResult(false);
        }

        var inputs = _store.Inputs
            .Where(input => input.AnalysisRunId == runId)
            .OrderBy(input => input.DocumentOrder)
            .ToArray();

        if (inputs.Length != run.InputCount ||
            inputs.Where((input, index) => input.DocumentOrder != index + 1).Any())
        {
            throw new AnalysisIntegrityException(
                "The analysis input snapshot does not match the input count.");
        }

        var results = _store.Results
            .Where(result => result.AnalysisRunId == runId)
            .OrderBy(result => result.DocumentOrder)
            .ToArray();

        if (results.Length != run.InputCount)
        {
            throw new AnalysisResultIntegrityException(
                "The analysis run does not have exactly one result per input document.");
        }

        for (var index = 0; index < inputs.Length; index++)
        {
            if (results[index].DatasetDocumentId != inputs[index].DatasetDocumentId ||
                results[index].DocumentOrder != inputs[index].DocumentOrder ||
                !string.Equals(results[index].TextHash, inputs[index].TextHash, StringComparison.Ordinal) ||
                results[index].Status != AnalysisDocumentStatus.Completed)
            {
                throw new AnalysisResultIntegrityException(
                    "A document result does not match the analysis input snapshot.");
            }
        }

        run.UpdateProgress(workerId.Trim(), results.Length, 0);

        try
        {
            run.Complete(
                workerId.Trim(),
                pipelineVersion,
                serviceVersion,
                outputSummary,
                summarySchemaVersion,
                nowUtc);
        }
        catch (DomainException exception)
        {
            throw new AnalysisResultIntegrityException(exception.Message);
        }

        return Task.FromResult(true);
    }

    public Task<bool> FailAsync(
        Guid runId,
        string workerId,
        long leaseToken,
        string errorCode,
        string errorMessage,
        CancellationToken cancellationToken = default)
    {
        var nowUtc = _store.Clock.UtcNow;
        var run = _store.FindRun(runId);

        if (run is null || !OwnsActiveLease(run, workerId, leaseToken, nowUtc))
        {
            return Task.FromResult(false);
        }

        run.Fail(workerId.Trim(), errorCode, errorMessage, nowUtc);
        return Task.FromResult(true);
    }

    public Task<bool> ReleaseLeaseAsync(
        Guid runId,
        string workerId,
        long leaseToken,
        CancellationToken cancellationToken = default)
    {
        var nowUtc = _store.Clock.UtcNow;
        var run = _store.FindRun(runId);

        if (run is null || !OwnsActiveLease(run, workerId, leaseToken, nowUtc))
        {
            return Task.FromResult(false);
        }

        run.ReleaseLease(workerId.Trim());
        return Task.FromResult(true);
    }

    private static bool OwnsActiveLease(
        AnalysisRun run,
        string workerId,
        long leaseToken,
        DateTimeOffset nowUtc) =>
        run.Status == AnalysisStatus.Processing &&
        string.Equals(run.LockedBy, workerId.Trim(), StringComparison.Ordinal) &&
        run.LockedUntilUtc is not null &&
        run.LockedUntilUtc > nowUtc &&
        run.LeaseGeneration == leaseToken;
}

internal sealed class InMemoryAnalysisDocumentResultRepository : IAnalysisDocumentResultRepository
{
    private readonly AnalysisTestStore _store;

    public InMemoryAnalysisDocumentResultRepository(AnalysisTestStore store)
    {
        _store = store;
    }

    public Task<AnalysisDocumentResult?> GetAsync(
        Guid runId,
        Guid documentId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(_store.Results.FirstOrDefault(result =>
            result.AnalysisRunId == runId && result.DatasetDocumentId == documentId));

    public Task<(IReadOnlyList<AnalysisDocumentResult> Items, int TotalCount)> ListAsync(
        Guid runId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var items = _store.Results
            .Where(result => result.AnalysisRunId == runId)
            .OrderBy(result => result.DocumentOrder)
            .ThenBy(result => result.Id)
            .ToArray();
        var pageItems = items.Skip((page - 1) * pageSize).Take(pageSize).ToArray();

        return Task.FromResult(((IReadOnlyList<AnalysisDocumentResult>)pageItems, items.Length));
    }

    public Task<IReadOnlyList<AnalysisDocumentResultIdentity>> GetIdentitiesAsync(
        Guid runId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<AnalysisDocumentResultIdentity>>(_store.Results
            .Where(result => result.AnalysisRunId == runId)
            .OrderBy(result => result.DocumentOrder)
            .ThenBy(result => result.Id)
            .Select(result => new AnalysisDocumentResultIdentity(
                result.DatasetDocumentId,
                result.TextHash,
                result.DocumentOrder,
                result.Status))
            .ToArray());

    public Task<AnalysisResultAggregates> GetAggregatesAsync(
        Guid runId,
        CancellationToken cancellationToken = default)
    {
        var results = _store.Results.Where(result => result.AnalysisRunId == runId).ToArray();

        return Task.FromResult(new AnalysisResultAggregates(
            results.Count(result => result.Status == AnalysisDocumentStatus.Completed),
            results.Count(result => result.Status == AnalysisDocumentStatus.Failed),
            results.Sum(result => (long)result.RawCharacterCount),
            results.Sum(result => (long)result.RawCharacterCountWithoutWhitespace),
            results.Sum(result => (long)result.RawUtf8ByteCount),
            results.Sum(result => (long)result.NormalizedCharacterCount),
            results.Sum(result => (long)result.NormalizedCharacterCountWithoutWhitespace),
            results.Sum(result => (long)result.NormalizedUtf8ByteCount),
            results.Sum(result => (long)result.LineCount),
            results.Sum(result => (long)result.SentenceCount),
            results.Sum(result => (long)result.TokenCount),
            results.Sum(result => (long)result.WordTokenCount),
            results.Sum(result => (long)result.PunctuationTokenCount),
            results.Sum(result => (long)result.NumberTokenCount),
            results.Sum(result => (long)result.UrlTokenCount),
            results.Sum(result => (long)result.EmailTokenCount),
            results.Sum(result => (long)result.MentionTokenCount),
            results.Sum(result => (long)result.HashtagTokenCount),
            results.Sum(result => (long)result.EmojiTokenCount),
            results.Sum(result => (long)result.SymbolTokenCount),
            results.Sum(result => (long)result.ZwnjCount),
            results.Sum(result => (long)result.DigitCount)));
    }
}

internal sealed class InMemoryAnalysisNlpClient : IPersianNlpClient
{
    public List<PersianTextRequest> Requests { get; } = [];

    public Func<PersianTextRequest, CancellationToken, Task<PersianProcessResult>>? Handler { get; set; }

    public Exception? Failure { get; set; }

    public static PersianProcessResult BuildResult(
        PersianTextRequest request,
        string pipelineVersion = "persian_standard-1.0.0",
        string serviceVersion = "0.1.0",
        string configurationHash = "python-configuration-hash")
    {
        var text = request.Text;
        var runes = text.EnumerateRunes().ToArray();
        var tokens = new List<PersianNlpToken>();
        var position = 0;

        while (position < runes.Length)
        {
            if (Rune.IsWhiteSpace(runes[position]))
            {
                position++;
                continue;
            }

            var start = position;

            while (position < runes.Length && !Rune.IsWhiteSpace(runes[position]))
            {
                position++;
            }

            var tokenText = string.Concat(runes[start..position].Select(rune => rune.ToString()));
            tokens.Add(new PersianNlpToken(tokens.Count, tokenText, "word", start, position));
        }

        var tokenCount = tokens.Count;
        var uniqueCount = tokens.Select(token => token.Text).Distinct(StringComparer.Ordinal).Count();
        var withoutWhitespace = runes.Count(rune => !Rune.IsWhiteSpace(rune));
        var lines = text.Length == 0 ? 0 : text.Count(character => character == '\n') + 1;
        var statistics = new PersianTextStatistics(
            RawCharacterCount: runes.Length,
            RawCharacterCountWithoutWhitespace: withoutWhitespace,
            RawUtf8ByteCount: System.Text.Encoding.UTF8.GetByteCount(text),
            NormalizedCharacterCount: runes.Length,
            NormalizedCharacterCountWithoutWhitespace: withoutWhitespace,
            NormalizedUtf8ByteCount: System.Text.Encoding.UTF8.GetByteCount(text),
            LineCount: lines,
            SentenceCount: 1,
            TokenCount: tokenCount,
            WordTokenCount: tokenCount,
            UniqueTokenCount: uniqueCount,
            UniqueWordCount: uniqueCount,
            AverageWordLength: tokenCount == 0
                ? null
                : Math.Round(tokens.Average(token => token.Text.EnumerateRunes().Count()), 4, MidpointRounding.ToEven),
            PunctuationTokenCount: 0,
            NumberTokenCount: 0,
            UrlTokenCount: 0,
            EmailTokenCount: 0,
            MentionTokenCount: 0,
            HashtagTokenCount: 0,
            EmojiTokenCount: 0,
            SymbolTokenCount: 0,
            ZwnjCount: text.Count(character => character == '\u200C'),
            DigitCount: runes.Count(Rune.IsDigit),
            TopWords: Array.Empty<PersianTopWord>());

        return new PersianProcessResult(
            text,
            text,
            pipelineVersion,
            serviceVersion,
            configurationHash,
            new[] { "unicode_nfc" },
            new PersianAppliedConfiguration(
                request.Options ?? new PersianNlpOptions(),
                new PersianTokenizerMetadata("hazm", "0.12.1", "1")),
            tokens,
            statistics);
    }

    public Task<PersianProcessResult> ProcessAsync(
        PersianTextRequest request,
        CancellationToken cancellationToken = default)
    {
        Requests.Add(request);

        if (Handler is not null)
        {
            return Handler(request, cancellationToken);
        }

        if (Failure is not null)
        {
            throw Failure;
        }

        return Task.FromResult(BuildResult(request));
    }

    public Task<PersianNormalizeResult> NormalizeAsync(
        PersianTextRequest request,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<PersianTokenizeResult> TokenizeAsync(
        PersianTextRequest request,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<PersianStatisticsResult> GetStatisticsAsync(
        PersianStatisticsRequest request,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<PersianAiHealth> CheckHealthAsync(CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();
}

internal sealed class AnalysisTestContext
{
    public DatasetTestContext Dataset { get; }

    public AnalysisTestStore Store { get; } = new();

    public InMemoryAnalysisRunRepository Runs { get; }

    public InMemoryAnalysisDocumentResultRepository Results { get; }

    public InMemoryAnalysisNlpClient NlpClient { get; } = new();

    public AnalysisWorkerOptions WorkerOptions { get; }

    public AnalysisTestContext(
        DatasetTestContext? dataset = null,
        AnalysisWorkerOptions? workerOptions = null)
    {
        Dataset = dataset ?? new DatasetTestContext(
            datasetStatus: DatasetStatus.Active,
            versionStatus: DatasetVersionStatus.Published);
        Store.Clock = Dataset.Clock;
        Store.Documents = Dataset.Documents;
        Store.DatasetId = Dataset.Dataset.Id;
        Runs = new InMemoryAnalysisRunRepository(Store);
        Results = new InMemoryAnalysisDocumentResultRepository(Store);
        WorkerOptions = workerOptions ?? new AnalysisWorkerOptions
        {
            Enabled = true,
            WorkerId = "test-worker",
            ChunkSize = 2,
            LeaseSeconds = 120
        };
    }
}
