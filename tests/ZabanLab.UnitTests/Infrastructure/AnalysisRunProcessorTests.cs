using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Models.Ai;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.TextAnalysis.Contracts;
using ZabanLab.Domain.Modules.Datasets;
using ZabanLab.Domain.Modules.TextAnalysis;
using ZabanLab.Infrastructure.Options;
using ZabanLab.Infrastructure.Services;
using ZabanLab.UnitTests.TestDoubles;

namespace ZabanLab.UnitTests.Infrastructure;

public sealed class AnalysisRunProcessorTests
{
    private static readonly AnalysisRunMetadata DefaultMetadata = new(
        "persian_standard-1.0.0",
        "0.1.0",
        "python-configuration-hash",
        "hazm",
        "0.12.1",
        "1");

    private static AnalysisRunProcessor CreateProcessor(
        AnalysisTestContext context,
        IDatasetDocumentRepository? documents = null,
        string workerId = "test-worker") =>
        new(
            context.Runs,
            context.Results,
            documents ?? context.Dataset.Documents,
            context.Dataset.Versions,
            context.NlpClient,
            Options.Create(new AnalysisWorkerOptions
            {
                Enabled = true,
                WorkerId = workerId,
                ChunkSize = context.WorkerOptions.ChunkSize,
                LeaseSeconds = context.WorkerOptions.LeaseSeconds
            }),
            NullLogger<AnalysisRunProcessor>.Instance);

    private static string ValidSnapshot(PersianNlpOptions? options = null) =>
        AnalysisConfiguration.Create(options ?? new PersianNlpOptions()).Json;

    private static void SeedDocuments(AnalysisTestContext context, int count)
    {
        for (var index = 1; index <= count; index++)
        {
            context.Dataset.SeedDocument($"doc-{index}", $"متن شماره {index}");
        }
    }

    private static AnalysisDocumentResult CompletedResultFor(
        AnalysisTestContext context,
        AnalysisRun run,
        int index)
    {
        var document = context.Dataset.Documents.Documents
            .OrderBy(item => item.CreatedAtUtc)
            .ThenBy(item => item.Id)
            .ElementAt(index);
        var statistics = InMemoryAnalysisNlpClient.BuildResult(
            new PersianTextRequest(document.Text, new PersianNlpOptions())).Statistics.ToMetrics();

        return AnalysisDocumentResult.CreateCompleted(
            run.Id,
            document.Id,
            document.ExternalId,
            document.TextHash,
            index + 1,
            statistics);
    }

    [Fact]
    public async Task ProcessNext_NoEligibleRun_ReturnsFalse()
    {
        var context = new AnalysisTestContext();
        var processor = CreateProcessor(context);

        var processed = await processor.ProcessNextAsync(CancellationToken.None);

        Assert.False(processed);
        Assert.Empty(context.NlpClient.Requests);
    }

    [Fact]
    public async Task ProcessNext_SuccessfulRun_ProcessesChunksPersistsResultsAndCompletes()
    {
        var context = new AnalysisTestContext(
            workerOptions: new AnalysisWorkerOptions
            {
                Enabled = true,
                WorkerId = "test-worker",
                ChunkSize = 2,
                LeaseSeconds = 120
            });
        SeedDocuments(context, 5);
        var options = new PersianNlpOptions { DigitPolicy = "persian", WhitespaceMode = "preserve" };
        var run = context.Store.SeedRun(
            context.Dataset.Version.Id,
            inputCount: 5,
            configurationSnapshot: ValidSnapshot(options));
        var documents = new RecordingDocumentRepository(context.Dataset.Documents);
        var processor = CreateProcessor(context, documents);

        var processed = await processor.ProcessNextAsync(CancellationToken.None);

        Assert.True(processed);
        Assert.Equal(AnalysisStatus.Completed, run.Status);
        Assert.Equal(5, run.InputCount);
        Assert.Equal(5, run.ProcessedCount);
        Assert.Equal(0, run.FailedCount);
        Assert.Equal(1, run.AttemptCount);
        Assert.Equal("persian_standard-1.0.0", run.PipelineVersion);
        Assert.Equal("0.1.0", run.ServiceVersion);
        Assert.Equal("python-configuration-hash", run.PythonConfigurationHash);
        Assert.Equal("hazm", run.TokenizerImplementation);
        Assert.Equal("0.12.1", run.TokenizerVersion);
        Assert.Equal("1", run.TokenizerAdapterVersion);
        Assert.NotNull(run.StartedAtUtc);
        Assert.NotNull(run.CompletedAtUtc);
        Assert.Null(run.LockedBy);
        Assert.Null(run.LockedUntilUtc);
        Assert.Equal("1.0.0", run.SummarySchemaVersion);

        var summary = AnalysisJson.Deserialize<AnalysisOutputSummary>(run.OutputSummary);
        Assert.NotNull(summary);
        Assert.Equal(5, summary!.CompletedDocumentCount);
        Assert.Equal(5, summary.InputCount);
        Assert.Equal("python-configuration-hash", summary.PythonConfigurationHash);
        Assert.Equal("hazm", summary.TokenizerImplementation);
        Assert.Equal("0.12.1", summary.TokenizerVersion);
        Assert.Equal("1", summary.TokenizerAdapterVersion);

        Assert.Equal(5, context.NlpClient.Requests.Count);
        Assert.All(context.NlpClient.Requests, request =>
        {
            Assert.Equal("persian", request.Options!.DigitPolicy);
            Assert.Equal("preserve", request.Options.WhitespaceMode);
        });

        var results = context.Store.Results
            .Where(result => result.AnalysisRunId == run.Id)
            .OrderBy(result => result.DocumentOrder)
            .ToArray();
        Assert.Equal(5, results.Length);
        Assert.All(results, result => Assert.Equal(AnalysisDocumentStatus.Completed, result.Status));
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, results.Select(result => result.DocumentOrder).ToArray());
        Assert.Equal(
            context.Dataset.Documents.Documents.OrderBy(document => document.Id).Select(document => document.TextHash).OrderBy(hash => hash),
            results.Select(result => result.TextHash).OrderBy(hash => hash));

        // Bounded chunk reads: 5 documents with chunk size 2 mean pages 1, 2 and 3, never a larger page.
        Assert.Equal(new[] { 2, 2, 2 }, documents.PageSizes.Take(3).ToArray());
        Assert.All(documents.PageSizes, size => Assert.InRange(size, 1, 2));
    }

    [Fact]
    public async Task ProcessNext_DuringNlpCall_RunIsProcessingWithLease()
    {
        var context = new AnalysisTestContext();
        SeedDocuments(context, 1);
        var run = context.Store.SeedRun(
            context.Dataset.Version.Id,
            inputCount: 1,
            configurationSnapshot: ValidSnapshot());
        AnalysisStatus? observedStatus = null;
        string? observedWorker = null;
        context.NlpClient.Handler = (request, token) =>
        {
            observedStatus = run.Status;
            observedWorker = run.LockedBy;
            return Task.FromResult(InMemoryAnalysisNlpClient.BuildResult(request));
        };

        await CreateProcessor(context).ProcessNextAsync(CancellationToken.None);

        Assert.Equal(AnalysisStatus.Processing, observedStatus);
        Assert.Equal("test-worker", observedWorker);
        Assert.Equal(AnalysisStatus.Completed, run.Status);
    }

    [Fact]
    public async Task ProcessNext_ExternalServiceFailure_MarksRunFailedAndRecordsFailedDocument()
    {
        var context = new AnalysisTestContext();
        SeedDocuments(context, 2);
        var run = context.Store.SeedRun(
            context.Dataset.Version.Id,
            inputCount: 2,
            configurationSnapshot: ValidSnapshot());
        context.NlpClient.Handler = (_, _) =>
            throw new ExternalServiceException("The AI service is unavailable.");

        var processed = await CreateProcessor(context).ProcessNextAsync(CancellationToken.None);

        Assert.True(processed);
        Assert.Equal(AnalysisStatus.Failed, run.Status);
        Assert.Equal(AnalysisFailureCodes.ExternalServiceFailed, run.ErrorCode);
        Assert.Equal("The AI service is unavailable.", run.ErrorMessage);
        Assert.NotNull(run.FailedAtUtc);
        Assert.Null(run.LockedBy);
        Assert.Single(context.NlpClient.Requests);

        var result = Assert.Single(context.Store.Results);
        Assert.Equal(AnalysisDocumentStatus.Failed, result.Status);
        Assert.Equal(AnalysisFailureCodes.DocumentProcessingFailed, result.ErrorCode);
        Assert.Equal(1, result.DocumentOrder);
    }

    [Fact]
    public async Task ProcessNext_PartialDocumentFailure_KeepsEarlierResultsAndStops()
    {
        var context = new AnalysisTestContext();
        context.Dataset.SeedDocument("doc-1", "متن اول");
        context.Dataset.SeedDocument("doc-2", "متن دوم");
        context.Dataset.SeedDocument("doc-3", "متن سوم");
        var ordered = await context.Dataset.Documents.ListByVersionAsync(context.Dataset.Version.Id);
        var failingText = ordered[1].Text;
        var run = context.Store.SeedRun(
            context.Dataset.Version.Id,
            inputCount: 3,
            configurationSnapshot: ValidSnapshot());
        context.NlpClient.Handler = (request, _) =>
        {
            if (request.Text == failingText)
            {
                throw new ExternalServiceException("The AI service is unavailable.");
            }

            return Task.FromResult(InMemoryAnalysisNlpClient.BuildResult(request));
        };

        await CreateProcessor(context).ProcessNextAsync(CancellationToken.None);

        Assert.Equal(AnalysisStatus.Failed, run.Status);
        Assert.Equal(2, context.NlpClient.Requests.Count);
        Assert.Equal(1, run.ProcessedCount);
        Assert.Equal(1, run.FailedCount);
        Assert.Equal("persian_standard-1.0.0", run.PipelineVersion);
        Assert.Equal("python-configuration-hash", run.PythonConfigurationHash);

        var results = context.Store.Results
            .Where(result => result.AnalysisRunId == run.Id)
            .OrderBy(result => result.DocumentOrder)
            .ToArray();
        Assert.Equal(2, results.Length);
        Assert.Equal(AnalysisDocumentStatus.Completed, results[0].Status);
        Assert.Equal(AnalysisDocumentStatus.Failed, results[1].Status);
        Assert.DoesNotContain(results, result => result.DocumentOrder == 3);
    }

    [Fact]
    public async Task ProcessNext_Cancellation_ReleasesLeaseBackToPending()
    {
        var context = new AnalysisTestContext();
        SeedDocuments(context, 2);
        var run = context.Store.SeedRun(
            context.Dataset.Version.Id,
            inputCount: 2,
            configurationSnapshot: ValidSnapshot());
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        context.NlpClient.Handler = async (_, token) =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
            throw new InvalidOperationException("Unreachable.");
        };
        var processor = CreateProcessor(context);
        using var cancellation = new CancellationTokenSource();

        var processing = Task.Run(() => processor.ProcessNextAsync(cancellation.Token));
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => processing);

        Assert.Equal(AnalysisStatus.Pending, run.Status);
        Assert.Null(run.LockedBy);
        Assert.Null(run.LockedUntilUtc);
        Assert.Null(run.FailedAtUtc);
        Assert.Null(run.ErrorCode);
        Assert.Empty(context.Store.Results);
    }

    [Fact]
    public async Task ProcessNext_CancellationAfterMetadataAndPartialResult_IsRecoverable()
    {
        var context = new AnalysisTestContext();
        context.Dataset.SeedDocument("doc-1", "متن اول");
        context.Dataset.SeedDocument("doc-2", "متن دوم");
        var run = context.Store.SeedRun(
            context.Dataset.Version.Id,
            inputCount: 2,
            configurationSnapshot: ValidSnapshot());
        var secondCallStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        context.NlpClient.Handler = async (request, token) =>
        {
            if (Interlocked.Increment(ref calls) == 2)
            {
                secondCallStarted.TrySetResult();
                await Task.Delay(Timeout.Infinite, token);
            }

            return InMemoryAnalysisNlpClient.BuildResult(request);
        };
        var processor = CreateProcessor(context);
        using var cancellation = new CancellationTokenSource();

        var processing = Task.Run(() => processor.ProcessNextAsync(cancellation.Token));
        await secondCallStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => processing);

        Assert.Equal(AnalysisStatus.Pending, run.Status);
        Assert.Null(run.LockedBy);
        Assert.Equal("persian_standard-1.0.0", run.PipelineVersion);
        Assert.Equal("python-configuration-hash", run.PythonConfigurationHash);
        Assert.Equal("hazm", run.TokenizerImplementation);
        Assert.Single(context.Store.Results, result => result.AnalysisRunId == run.Id);

        context.NlpClient.Handler = (request, _) =>
            Task.FromResult(InMemoryAnalysisNlpClient.BuildResult(request));
        var recovered = await CreateProcessor(context, workerId: "recovery-worker")
            .ProcessNextAsync(CancellationToken.None);

        Assert.True(recovered);
        Assert.Equal(AnalysisStatus.Completed, run.Status);
        Assert.Equal(2, run.AttemptCount);
        Assert.Equal(2, run.ProcessedCount);
        Assert.Equal(0, run.FailedCount);
        Assert.Equal(2, context.Store.Results.Count(result => result.AnalysisRunId == run.Id));
        Assert.Equal("persian_standard-1.0.0", run.PipelineVersion);
        Assert.Equal("python-configuration-hash", run.PythonConfigurationHash);
    }

    [Fact]
    public async Task ProcessNext_ExpiredLeaseFromCrashedWorker_ReclaimsAndUpsertsWithoutDuplicates()
    {
        var context = new AnalysisTestContext();
        SeedDocuments(context, 3);
        var run = context.Store.SeedRun(
            context.Dataset.Version.Id,
            inputCount: 3,
            configurationSnapshot: ValidSnapshot());
        var start = context.Dataset.Clock.UtcNow;
        run.StartProcessing("dead-worker", start, start.AddSeconds(1));

        var recorded = await context.Runs.RecordPipelineMetadataAsync(
            run.Id,
            "dead-worker",
            run.LeaseGeneration,
            DefaultMetadata);
        Assert.True(recorded);

        var partial = CompletedResultFor(context, run, 0);
        await context.Runs.SaveDocumentResultAsync(
            run.Id,
            "dead-worker",
            run.LeaseGeneration,
            partial,
            TimeSpan.FromSeconds(1));

        context.Store.Clock = new FixedClock(start.AddMinutes(1));
        var processor = CreateProcessor(context, workerId: "recovery-worker");

        var processed = await processor.ProcessNextAsync(CancellationToken.None);

        Assert.True(processed);
        Assert.Equal(AnalysisStatus.Completed, run.Status);
        Assert.Equal(2, run.AttemptCount);
        Assert.Equal(3, run.ProcessedCount);
        Assert.Equal(0, run.FailedCount);
        Assert.Equal(3, context.Store.Results.Count(result => result.AnalysisRunId == run.Id));
        Assert.Equal(3, context.Store.Results
            .Where(result => result.AnalysisRunId == run.Id)
            .Select(result => result.DatasetDocumentId)
            .Distinct()
            .Count());
        Assert.Equal(2, context.NlpClient.Requests.Count);
        Assert.Equal(DefaultMetadata.PipelineVersion, run.PipelineVersion);
        Assert.Equal(DefaultMetadata.ServiceVersion, run.ServiceVersion);
        Assert.Equal(DefaultMetadata.PythonConfigurationHash, run.PythonConfigurationHash);
        Assert.Equal(DefaultMetadata.TokenizerImplementation, run.TokenizerImplementation);
        Assert.Equal(DefaultMetadata.TokenizerVersion, run.TokenizerVersion);
        Assert.Equal(DefaultMetadata.TokenizerAdapterVersion, run.TokenizerAdapterVersion);
    }

    [Fact]
    public async Task ProcessNext_ContractMismatchBetweenDocuments_MarksRunFailed()
    {
        var context = new AnalysisTestContext();
        SeedDocuments(context, 2);
        var run = context.Store.SeedRun(
            context.Dataset.Version.Id,
            inputCount: 2,
            configurationSnapshot: ValidSnapshot());
        var calls = 0;
        context.NlpClient.Handler = (request, _) =>
        {
            calls++;
            return Task.FromResult(InMemoryAnalysisNlpClient.BuildResult(
                request,
                pipelineVersion: calls == 1
                    ? "persian_standard-1.0.0"
                    : "persian_standard-2.0.0"));
        };

        await CreateProcessor(context).ProcessNextAsync(CancellationToken.None);

        Assert.Equal(AnalysisStatus.Failed, run.Status);
        Assert.Equal(AnalysisFailureCodes.ContractMismatch, run.ErrorCode);
        Assert.Equal("The AI service returned an unexpected pipeline or configuration.", run.ErrorMessage);
        Assert.Equal("persian_standard-1.0.0", run.PipelineVersion);
        Assert.Single(context.Store.Results, result => result.AnalysisRunId == run.Id);
    }

    [Fact]
    public async Task ProcessNext_AppliedNormalizationChanged_MarksRunFailed()
    {
        var context = new AnalysisTestContext();
        SeedDocuments(context, 1);
        var requested = new PersianNlpOptions { DigitPolicy = "persian" };
        var run = context.Store.SeedRun(
            context.Dataset.Version.Id,
            inputCount: 1,
            configurationSnapshot: ValidSnapshot(requested));
        context.NlpClient.Handler = (request, _) => Task.FromResult(
            InMemoryAnalysisNlpClient.BuildResult(request) with
            {
                AppliedConfiguration = new PersianAppliedConfiguration(
                    new PersianNlpOptions { DigitPolicy = "latin" },
                    new PersianTokenizerMetadata("hazm", "0.12.1", "1"))
            });

        await CreateProcessor(context).ProcessNextAsync(CancellationToken.None);

        Assert.Equal(AnalysisStatus.Failed, run.Status);
        Assert.Equal(AnalysisFailureCodes.ContractMismatch, run.ErrorCode);
        Assert.Empty(context.Store.Results);
    }

    [Fact]
    public async Task ProcessNext_TokenizerChangedOnLaterResponse_MarksRunFailed()
    {
        var context = new AnalysisTestContext();
        SeedDocuments(context, 2);
        var run = context.Store.SeedRun(
            context.Dataset.Version.Id,
            inputCount: 2,
            configurationSnapshot: ValidSnapshot());
        var calls = 0;
        context.NlpClient.Handler = (request, _) =>
        {
            calls++;
            var result = InMemoryAnalysisNlpClient.BuildResult(request);
            if (calls == 2)
            {
                return Task.FromResult(result with
                {
                    AppliedConfiguration = result.AppliedConfiguration with
                    {
                        Tokenizer = new PersianTokenizerMetadata("hazm", "0.13.0", "1")
                    }
                });
            }

            return Task.FromResult(result);
        };

        await CreateProcessor(context).ProcessNextAsync(CancellationToken.None);

        Assert.Equal(AnalysisStatus.Failed, run.Status);
        Assert.Equal(AnalysisFailureCodes.ContractMismatch, run.ErrorCode);
        Assert.Single(context.Store.Results, result => result.AnalysisRunId == run.Id);
    }

    [Fact]
    public async Task ProcessNext_PartialPersistedMetadata_MarksRunFailedAsInvalidMetadata()
    {
        var context = new AnalysisTestContext();
        SeedDocuments(context, 1);
        var run = context.Store.SeedRun(
            context.Dataset.Version.Id,
            inputCount: 1,
            configurationSnapshot: ValidSnapshot());
        // Simulate partially persisted metadata through a reflection-free setter path:
        // SetProcessingMetadata rejects partial input, so use a full record then clear one
        // field only in the test store copy through EF-like property assignment is not possible.
        // Instead verify the repository rejects partial metadata while recording.
        var start = context.Dataset.Clock.UtcNow;
        run.StartProcessing("dead-worker", start, start.AddSeconds(60));
        var field = typeof(AnalysisRun).GetProperty(nameof(AnalysisRun.TokenizerVersion))!;
        field.SetValue(run, "0.12.1");
        context.Store.Clock = new FixedClock(start.AddMinutes(5));

        await CreateProcessor(context, workerId: "recovery-worker").ProcessNextAsync(CancellationToken.None);

        Assert.Equal(AnalysisStatus.Failed, run.Status);
        Assert.Equal(AnalysisFailureCodes.InvalidMetadata, run.ErrorCode);
        Assert.Empty(context.NlpClient.Requests);
    }

    [Fact]
    public async Task ProcessNext_InputCountChanged_MarksRunFailed()
    {
        var context = new AnalysisTestContext();
        SeedDocuments(context, 1);
        var run = context.Store.SeedRun(
            context.Dataset.Version.Id,
            inputCount: 2,
            configurationSnapshot: ValidSnapshot());

        await CreateProcessor(context).ProcessNextAsync(CancellationToken.None);

        Assert.Equal(AnalysisStatus.Failed, run.Status);
        Assert.Equal(AnalysisFailureCodes.InputChanged, run.ErrorCode);
        Assert.Equal("The dataset version content no longer matches the analysis input.", run.ErrorMessage);
        Assert.Empty(context.NlpClient.Requests);
    }

    [Fact]
    public async Task ProcessNext_InvalidStoredConfiguration_MarksRunFailed()
    {
        var context = new AnalysisTestContext();
        SeedDocuments(context, 1);
        var run = context.Store.SeedRun(
            context.Dataset.Version.Id,
            inputCount: 1,
            configurationSnapshot: "not-json");

        await CreateProcessor(context).ProcessNextAsync(CancellationToken.None);

        Assert.Equal(AnalysisStatus.Failed, run.Status);
        Assert.Equal(AnalysisFailureCodes.InvalidConfiguration, run.ErrorCode);
        Assert.Empty(context.NlpClient.Requests);
    }

    [Fact]
    public async Task ProcessNext_TamperedConfigurationSnapshot_MarksRunFailed()
    {
        var context = new AnalysisTestContext();
        SeedDocuments(context, 1);
        var run = context.Store.SeedRun(
            context.Dataset.Version.Id,
            inputCount: 1,
            configurationSnapshot: ValidSnapshot());
        var tampered = AnalysisConfiguration.Create(new PersianNlpOptions { DigitPolicy = "latin" }).Json;
        var field = typeof(AnalysisRun).GetProperty(nameof(AnalysisRun.ConfigurationSnapshot))!;
        field.SetValue(run, tampered);

        await CreateProcessor(context).ProcessNextAsync(CancellationToken.None);

        Assert.Equal(AnalysisStatus.Failed, run.Status);
        Assert.Equal(AnalysisFailureCodes.InvalidConfiguration, run.ErrorCode);
        Assert.Empty(context.NlpClient.Requests);
    }

    [Fact]
    public void Configuration_StrictNormalizationValidationRejectsTampering()
    {
        var original = AnalysisConfiguration.Create(new PersianNlpOptions());
        var tampered = original.Json.Replace("\"preserve\"", "\"latin\"", StringComparison.Ordinal);

        Assert.NotNull(AnalysisConfiguration.TryReadNormalization(original.Json, original.Hash));
        Assert.Null(AnalysisConfiguration.TryReadNormalization(tampered, original.Hash));
        Assert.Null(AnalysisConfiguration.TryReadNormalization(
            "{\"contractVersion\":1,\"normalization\":{},\"extra\":true}"));
        Assert.Null(AnalysisConfiguration.TryReadNormalization(
            "{\"contractVersion\":1,\"normalization\":{\"whitespaceMode\":\"collapse\",\"digitPolicy\":\"preserve\",\"removeDiacritics\":false,\"removeTatweel\":false,\"removePunctuation\":false,\"removeStopWords\":false,\"lowercaseEnglish\":false,\"extra\":false}}"));
        Assert.Null(AnalysisConfiguration.TryReadNormalization(
            "{\"contractVersion\":1,\"normalization\":{\"whitespaceMode\":\"collapse\",\"digitPolicy\":\"preserve\",\"removeDiacritics\":\"false\",\"removeTatweel\":false,\"removePunctuation\":false,\"removeStopWords\":false,\"lowercaseEnglish\":false}}"));
        Assert.Null(AnalysisConfiguration.TryReadNormalization(
            "{\"contractVersion\":1.5,\"normalization\":{\"whitespaceMode\":\"collapse\",\"digitPolicy\":\"preserve\",\"removeDiacritics\":false,\"removeTatweel\":false,\"removePunctuation\":false,\"removeStopWords\":false,\"lowercaseEnglish\":false}}"));
    }

    [Fact]
    public async Task ProcessNext_FailedDocumentRetry_TransitionsFailedToCompleted()
    {
        var context = new AnalysisTestContext();
        SeedDocuments(context, 1);
        var run = context.Store.SeedRun(
            context.Dataset.Version.Id,
            inputCount: 1,
            configurationSnapshot: ValidSnapshot());
        var start = context.Dataset.Clock.UtcNow;
        run.StartProcessing("worker-1", start, start.AddMinutes(2));
        var document = context.Dataset.Documents.Documents.Single();
        var failed = AnalysisDocumentResult.CreateFailed(
            run.Id,
            document.Id,
            document.ExternalId,
            document.TextHash,
            1,
            AnalysisFailureCodes.DocumentProcessingFailed,
            "The document could not be analyzed.");
        await context.Runs.SaveDocumentResultAsync(
            run.Id, "worker-1", run.LeaseGeneration, failed, TimeSpan.FromMinutes(2));

        var retried = CompletedResultFor(context, run, 0);
        var progress = await context.Runs.SaveDocumentResultAsync(
            run.Id,
            "worker-1",
            run.LeaseGeneration,
            retried,
            TimeSpan.FromMinutes(2));

        Assert.Equal(new AnalysisRunProgress(1, 0), progress);
        Assert.Equal(AnalysisDocumentStatus.Completed,
            context.Store.Results.Single(result => result.AnalysisRunId == run.Id).Status);
        Assert.Equal(1, run.ProcessedCount);
        Assert.Equal(0, run.FailedCount);
    }

    [Fact]
    public async Task ProcessNext_CompletedDocumentRetry_TransitionsCompletedToFailed()
    {
        var context = new AnalysisTestContext();
        SeedDocuments(context, 1);
        var run = context.Store.SeedRun(
            context.Dataset.Version.Id,
            inputCount: 1,
            configurationSnapshot: ValidSnapshot());
        var start = context.Dataset.Clock.UtcNow;
        run.StartProcessing("worker-1", start, start.AddMinutes(2));
        var document = context.Dataset.Documents.Documents.Single();
        await context.Runs.SaveDocumentResultAsync(
            run.Id,
            "worker-1",
            run.LeaseGeneration,
            CompletedResultFor(context, run, 0),
            TimeSpan.FromMinutes(2));

        var failed = AnalysisDocumentResult.CreateFailed(
            run.Id,
            document.Id,
            document.ExternalId,
            document.TextHash,
            1,
            AnalysisFailureCodes.DocumentProcessingFailed,
            "The document could not be analyzed.");
        var progress = await context.Runs.SaveDocumentResultAsync(
            run.Id,
            "worker-1",
            run.LeaseGeneration,
            failed,
            TimeSpan.FromMinutes(2));

        Assert.Equal(new AnalysisRunProgress(0, 1), progress);
        Assert.Equal(AnalysisDocumentStatus.Failed,
            context.Store.Results.Single(result => result.AnalysisRunId == run.Id).Status);
        Assert.Equal(0, run.ProcessedCount);
        Assert.Equal(1, run.FailedCount);
    }

    [Fact]
    public async Task Repository_StaleWorkerCannotMutateReclaimedRun()
    {
        var context = new AnalysisTestContext();
        SeedDocuments(context, 1);
        var run = context.Store.SeedRun(
            context.Dataset.Version.Id,
            inputCount: 1,
            configurationSnapshot: ValidSnapshot());
        var start = context.Dataset.Clock.UtcNow;
        run.StartProcessing("worker-1", start, start.AddSeconds(1));
        context.Store.Clock = new FixedClock(start.AddMinutes(1));

        var reclaimed = await context.Runs.TryClaimNextAsync("worker-2", TimeSpan.FromMinutes(2));
        Assert.NotNull(reclaimed);
        Assert.Equal(2, reclaimed!.LeaseGeneration);

        Assert.Null(await context.Runs.SaveDocumentResultAsync(
            run.Id,
            "worker-1",
            1,
            CompletedResultFor(context, run, 0),
            TimeSpan.FromMinutes(2)));
        Assert.False(await context.Runs.CompleteAsync(
            run.Id, "worker-1", 1, "pipeline", "service", "{}", "1.0.0"));
        Assert.False(await context.Runs.FailAsync(run.Id, "worker-1", 1, "code", "message"));
        Assert.False(await context.Runs.ReleaseLeaseAsync(run.Id, "worker-1", 1));
        Assert.Equal("worker-2", run.LockedBy);
        Assert.Equal(AnalysisStatus.Processing, run.Status);
        Assert.Empty(context.Store.Results);
    }

    [Fact]
    public async Task Repository_CompleteRejectsMissingOrFailedResults()
    {
        var context = new AnalysisTestContext();
        context.Dataset.SeedDocument("doc-1", "متن اول");
        context.Dataset.SeedDocument("doc-2", "متن دوم");
        var run = context.Store.SeedRun(
            context.Dataset.Version.Id,
            inputCount: 2,
            configurationSnapshot: ValidSnapshot());
        var start = context.Dataset.Clock.UtcNow;
        run.StartProcessing("worker-1", start, start.AddMinutes(2));
        await context.Runs.RecordPipelineMetadataAsync(run.Id, "worker-1", run.LeaseGeneration, DefaultMetadata);
        await context.Runs.SaveDocumentResultAsync(
            run.Id, "worker-1", run.LeaseGeneration, CompletedResultFor(context, run, 0), TimeSpan.FromMinutes(2));

        await Assert.ThrowsAsync<AnalysisResultIntegrityException>(() =>
            context.Runs.CompleteAsync(
                run.Id, "worker-1", run.LeaseGeneration, DefaultMetadata.PipelineVersion, DefaultMetadata.ServiceVersion, "{}", "1.0.0"));

        var document = context.Dataset.Documents.Documents
            .OrderBy(item => item.CreatedAtUtc)
            .ThenBy(item => item.Id)
            .ElementAt(1);
        var failed = AnalysisDocumentResult.CreateFailed(
            run.Id, document.Id, document.ExternalId, document.TextHash, 2,
            AnalysisFailureCodes.DocumentProcessingFailed, "The document could not be analyzed.");
                await context.Runs.SaveDocumentResultAsync(
            run.Id, "worker-1", run.LeaseGeneration, failed, TimeSpan.FromMinutes(2));

        await Assert.ThrowsAsync<AnalysisResultIntegrityException>(() =>
            context.Runs.CompleteAsync(
                run.Id,
                "worker-1",
                run.LeaseGeneration,
                DefaultMetadata.PipelineVersion,
                DefaultMetadata.ServiceVersion,
                "{}",
                "1.0.0"));
        Assert.Equal(AnalysisStatus.Processing, run.Status);
    }

    [Fact]
    public async Task ProcessNext_InconsistentStatistics_MarksRunFailedAsContractMismatch()
    {
        var context = new AnalysisTestContext();
        SeedDocuments(context, 1);
        var run = context.Store.SeedRun(
            context.Dataset.Version.Id,
            inputCount: 1,
            configurationSnapshot: ValidSnapshot());
        context.NlpClient.Handler = (request, _) =>
        {
            var result = InMemoryAnalysisNlpClient.BuildResult(request);
            return Task.FromResult(result with
            {
                Statistics = result.Statistics with { TokenCount = result.Statistics.TokenCount + 1 }
            });
        };

        await CreateProcessor(context).ProcessNextAsync(CancellationToken.None);

        Assert.Equal(AnalysisStatus.Failed, run.Status);
        Assert.Equal(AnalysisFailureCodes.ContractMismatch, run.ErrorCode);
        Assert.Empty(context.Store.Results);
    }

    [Fact]
    public async Task Repository_SaveDocumentResult_RejectsMismatchedAnalysisRunId()
    {
        var context = new AnalysisTestContext();
        SeedDocuments(context, 1);
        var run = context.Store.SeedRun(
            context.Dataset.Version.Id,
            inputCount: 1,
            configurationSnapshot: ValidSnapshot());
        var start = context.Dataset.Clock.UtcNow;
        run.StartProcessing("worker-1", start, start.AddMinutes(2));
        var document = context.Dataset.Documents.Documents.Single();
        var metrics = InMemoryAnalysisNlpClient.BuildResult(
            new PersianTextRequest(document.Text, new PersianNlpOptions())).Statistics.ToMetrics();
        var foreign = AnalysisDocumentResult.CreateCompleted(
            Guid.CreateVersion7(),
            document.Id,
            document.ExternalId,
            document.TextHash,
            1,
            metrics);

        await Assert.ThrowsAsync<AnalysisIntegrityException>(() =>
            context.Runs.SaveDocumentResultAsync(
                run.Id,
                "worker-1",
                run.LeaseGeneration,
                foreign,
                TimeSpan.FromMinutes(2)));

        Assert.Empty(context.Store.Results);
        Assert.Equal(document.Id, context.Store.Inputs.Single().DatasetDocumentId);
    }

    [Fact]
    public async Task ProcessNext_LegacyPendingRunWithoutSnapshot_ReconstructsAndCompletes()
    {
        var context = new AnalysisTestContext();
        SeedDocuments(context, 2);
        var run = context.Store.SeedRun(
            context.Dataset.Version.Id,
            inputCount: 2,
            configurationSnapshot: ValidSnapshot());
        context.Store.Inputs.RemoveAll(input => input.AnalysisRunId == run.Id);

        var processed = await CreateProcessor(context).ProcessNextAsync(CancellationToken.None);

        Assert.True(processed);
        Assert.Equal(AnalysisStatus.Completed, run.Status);
        Assert.Equal(2, context.Store.Inputs.Count(input => input.AnalysisRunId == run.Id));
        Assert.Equal(2, context.Store.Results.Count(result => result.AnalysisRunId == run.Id));
    }

    [Fact]
    public async Task ProcessNext_LegacyExpiredProcessingRunWithoutSnapshot_ReclaimsAndCompletes()
    {
        var context = new AnalysisTestContext();
        SeedDocuments(context, 1);
        var run = context.Store.SeedRun(
            context.Dataset.Version.Id,
            inputCount: 1,
            configurationSnapshot: ValidSnapshot());
        context.Store.Inputs.RemoveAll(input => input.AnalysisRunId == run.Id);
        var start = context.Dataset.Clock.UtcNow;
        run.StartProcessing("legacy-worker", start, start.AddSeconds(1));
        context.Store.Clock = new FixedClock(start.AddMinutes(1));

        var processed = await CreateProcessor(context, workerId: "recovery-worker")
            .ProcessNextAsync(CancellationToken.None);

        Assert.True(processed);
        Assert.Equal(AnalysisStatus.Completed, run.Status);
        Assert.Equal(2, run.AttemptCount);
        Assert.Single(context.Store.Inputs, input => input.AnalysisRunId == run.Id);
        Assert.Single(context.Store.Results, result => result.AnalysisRunId == run.Id);
    }

    [Fact]
    public async Task ProcessNext_UnreconstructableLegacySnapshot_FailsWithDedicatedCode()
    {
        var context = new AnalysisTestContext();
        SeedDocuments(context, 1);
        var run = context.Store.SeedRun(
            context.Dataset.Version.Id,
            inputCount: 2,
            configurationSnapshot: ValidSnapshot());
        context.Store.Inputs.RemoveAll(input => input.AnalysisRunId == run.Id);

        var processed = await CreateProcessor(context).ProcessNextAsync(CancellationToken.None);

        Assert.True(processed);
        Assert.Equal(AnalysisStatus.Failed, run.Status);
        Assert.Equal(AnalysisFailureCodes.LegacySnapshotUnavailable, run.ErrorCode);
        Assert.NotEqual(AnalysisFailureCodes.InputChanged, run.ErrorCode);
        Assert.Empty(context.NlpClient.Requests);
        Assert.Empty(context.Store.Results);
    }

    [Fact]
    public async Task ProcessNext_ReclaimedRun_SkipsCompletedAndNeverDowngradesItOnRetryFailure()
    {
        var context = new AnalysisTestContext();
        context.Dataset.SeedDocument("doc-1", "متن اول");
        context.Dataset.SeedDocument("doc-2", "متن دوم");
        var run = context.Store.SeedRun(
            context.Dataset.Version.Id,
            inputCount: 2,
            configurationSnapshot: ValidSnapshot());
        var start = context.Dataset.Clock.UtcNow;
        run.StartProcessing("dead-worker", start, start.AddSeconds(1));
        Assert.True(await context.Runs.RecordPipelineMetadataAsync(
            run.Id, "dead-worker", run.LeaseGeneration, DefaultMetadata));
        var completedFirst = CompletedResultFor(context, run, 0);
        await context.Runs.SaveDocumentResultAsync(
            run.Id,
            "dead-worker",
            run.LeaseGeneration,
            completedFirst,
            TimeSpan.FromSeconds(1));
        context.Store.Clock = new FixedClock(start.AddMinutes(1));
        context.NlpClient.Handler = (_, _) =>
            throw new ExternalServiceException("The AI service is unavailable.");

        var processed = await CreateProcessor(context, workerId: "recovery-worker")
            .ProcessNextAsync(CancellationToken.None);

        Assert.True(processed);
        Assert.Equal(AnalysisStatus.Failed, run.Status);
        Assert.Equal(AnalysisFailureCodes.ExternalServiceFailed, run.ErrorCode);
        Assert.Single(context.NlpClient.Requests);
        var stored = context.Store.Results
            .Where(result => result.AnalysisRunId == run.Id)
            .OrderBy(result => result.DocumentOrder)
            .ToArray();
        Assert.Equal(2, stored.Length);
        Assert.Equal(AnalysisDocumentStatus.Completed, stored[0].Status);
        Assert.Equal(completedFirst.RawCharacterCount, stored[0].RawCharacterCount);
        Assert.Equal(AnalysisDocumentStatus.Failed, stored[1].Status);
    }

    [Fact]
    public void WorkerOptionsValidator_RejectsUnsafeLeaseAndInvalidSettings()
    {
        var ai = Options.Create(new AiServiceOptions
        {
            ProcessingTimeoutSeconds = 60,
            MaxRetries = 2
        });

        var validator = new AnalysisWorkerOptionsValidator(ai);

        Assert.True(validator.Validate(null, new AnalysisWorkerOptions
        {
            Enabled = true,
            LeaseSeconds = 65
        }).Failed);
        Assert.True(validator.Validate(null, new AnalysisWorkerOptions
        {
            Enabled = true,
            LeaseSeconds = 66
        }).Succeeded);
        Assert.True(validator.Validate(null, new AnalysisWorkerOptions
        {
            Enabled = false,
            LeaseSeconds = 10
        }).Succeeded);
        Assert.True(validator.Validate(null, new AnalysisWorkerOptions
        {
            Enabled = true,
            LeaseSeconds = 120,
            ChunkSize = 0
        }).Failed);
    }

    private sealed class RecordingDocumentRepository : IDatasetDocumentRepository
    {
        private readonly IDatasetDocumentRepository _inner;

        public RecordingDocumentRepository(IDatasetDocumentRepository inner)
        {
            _inner = inner;
        }

        public List<int> PageSizes { get; } = [];

        public Task<DatasetDocument?> GetByIdAsync(
            Guid datasetVersionId,
            Guid documentId,
            CancellationToken cancellationToken = default) =>
            _inner.GetByIdAsync(datasetVersionId, documentId, cancellationToken);

        public Task<IReadOnlyList<DatasetDocument>> ListByVersionAsync(
            Guid datasetVersionId,
            CancellationToken cancellationToken = default) =>
            _inner.ListByVersionAsync(datasetVersionId, cancellationToken);

        public Task<IReadOnlyList<DatasetDocumentSnapshot>> ListSnapshotsAsync(
            Guid datasetVersionId,
            CancellationToken cancellationToken = default) =>
            _inner.ListSnapshotsAsync(datasetVersionId, cancellationToken);

        public Task<(IReadOnlyList<DatasetDocument> Items, int TotalCount)> ListAsync(
            Guid datasetVersionId,
            int page,
            int pageSize,
            string? search,
            CancellationToken cancellationToken = default)
        {
            PageSizes.Add(pageSize);
            return _inner.ListAsync(datasetVersionId, page, pageSize, search, cancellationToken);
        }

        public Task<bool> ExternalIdExistsAsync(
            Guid datasetVersionId,
            string externalId,
            Guid? excludeDocumentId = null,
            CancellationToken cancellationToken = default) =>
            _inner.ExternalIdExistsAsync(datasetVersionId, externalId, excludeDocumentId, cancellationToken);

        public Task AddRangeAsync(
            IReadOnlyList<DatasetDocument> documents,
            CancellationToken cancellationToken = default) =>
            _inner.AddRangeAsync(documents, cancellationToken);

        public Task UpdateAsync(
            DatasetDocument document,
            CancellationToken cancellationToken = default) =>
            _inner.UpdateAsync(document, cancellationToken);

        public Task RemoveAsync(
            DatasetDocument document,
            CancellationToken cancellationToken = default) =>
            _inner.RemoveAsync(document, cancellationToken);
    }
}
