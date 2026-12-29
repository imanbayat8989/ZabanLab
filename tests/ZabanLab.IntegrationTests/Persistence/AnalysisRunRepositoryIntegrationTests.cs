using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Models.Ai;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.TextAnalysis.Contracts;
using ZabanLab.Domain.Modules.Datasets;
using ZabanLab.Domain.Modules.TextAnalysis;
using ZabanLab.Infrastructure.Options;
using ZabanLab.Infrastructure.Persistence;
using ZabanLab.Infrastructure.Services;
using ZabanLab.IntegrationTests.TestSupport;

namespace ZabanLab.IntegrationTests.Persistence;

[Collection(PostgresCollection.Name)]
public sealed class AnalysisRunRepositoryIntegrationTests
{
    private static readonly AnalysisRunMetadata DefaultMetadata = new(
        "persian_standard-1.0.0",
        "0.1.0",
        "python-configuration-hash",
        "hazm",
        "0.12.1",
        "1");

    private readonly PostgresApiFactory _factory;

    public AnalysisRunRepositoryIntegrationTests(PostgresApiFactory factory)
    {
        _factory = factory;
    }

    private sealed record Graph(
        Guid OwnerId,
        Guid ProjectId,
        Guid DatasetId,
        int VersionNumber,
        Guid VersionId,
        int ContentRevision,
        IReadOnlyList<DatasetDocument> Documents);

    private async Task<Graph> CreateGraphAsync(int documentCount, string prefix)
    {
        using var scope = _factory.Services.CreateScope();
        var ownerId = await DatasetIntegrationTestData.CreateUserAsync(scope, prefix);
        var project = await DatasetIntegrationTestData.CreateProjectAsync(scope, ownerId);
        var (dataset, version) = await DatasetIntegrationTestData.CreateDatasetAsync(scope, project.Id);
        version.MarkPublished(DateTimeOffset.UtcNow, ownerId);

        var versions = scope.ServiceProvider.GetRequiredService<IDatasetVersionRepository>();
        var documents = scope.ServiceProvider.GetRequiredService<IDatasetDocumentRepository>();
        var created = new List<DatasetDocument>();

        for (var index = 1; index <= documentCount; index++)
        {
            created.Add(DatasetDocument.Create(
                version.Id,
                $"متن آزمایشی شماره {index} برای تحلیل",
                $"doc-{index}",
                $"Document {index}"));
        }

        await versions.UpdateAsync(version);
        await documents.AddRangeAsync(created);
        var ordered = await documents.ListByVersionAsync(version.Id);

        return new Graph(
            ownerId,
            project.Id,
            dataset.Id,
            version.VersionNumber,
            version.Id,
            version.ContentRevision,
            ordered);
    }

    private static (AnalysisRun Run, AnalysisRunInputDocument[] Inputs) CreateRun(
        Graph graph,
        int? inputCount = null,
        PersianNlpOptions? options = null)
    {
        var configuration = AnalysisConfiguration.Create(options ?? new PersianNlpOptions());
        var count = inputCount ?? graph.Documents.Count;

        var run = AnalysisRun.Create(
            graph.ProjectId,
            graph.DatasetId,
            graph.VersionId,
            graph.VersionNumber,
            graph.ContentRevision,
            AnalysisType.TextPreprocessing,
            configuration.Json,
            configuration.Hash,
            count,
            graph.OwnerId);

        var inputs = graph.Documents
            .Take(count)
            .Select((document, index) => new AnalysisRunInputDocument(
                run.Id,
                document.Id,
                document.TextHash,
                index + 1))
            .ToArray();

        return (run, inputs);
    }

    private static AnalysisDocumentMetrics Metrics(int rawCharacters = 10, int tokens = 2) =>
        new(
            rawCharacters,
            rawCharacters - 2,
            rawCharacters * 2,
            rawCharacters,
            rawCharacters - 2,
            rawCharacters * 2,
            1,
            1,
            tokens,
            tokens,
            tokens,
            tokens,
            2.5,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            1,
            0);

    private static AnalysisDocumentResult CompletedResult(
        Guid runId,
        DatasetDocument document,
        int documentOrder,
        AnalysisDocumentMetrics metrics) =>
        AnalysisDocumentResult.CreateCompleted(
            runId,
            document.Id,
            document.ExternalId,
            document.TextHash,
            documentOrder,
            metrics);

    private static AnalysisDocumentResult FailedResult(
        Guid runId,
        DatasetDocument document,
        int documentOrder) =>
        AnalysisDocumentResult.CreateFailed(
            runId,
            document.Id,
            document.ExternalId,
            document.TextHash,
            documentOrder,
            AnalysisFailureCodes.DocumentProcessingFailed,
            "The document could not be analyzed.");

    private async Task ExecuteSqlAsync(FormattableString sql)
    {
        using var scope = _factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ZabanLabDbContext>();
        await dbContext.Database.ExecuteSqlInterpolatedAsync(sql);
    }

    private Task ExpireLeaseAsync(Guid runId) =>
        ExecuteSqlAsync($"""
            UPDATE analysis_runs
            SET "LockedUntilUtc" = clock_timestamp() - interval '1 second'
            WHERE "Id" = {runId}
            """);

    private async Task DrainEligibleRunsAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var runs = scope.ServiceProvider.GetRequiredService<IAnalysisRunRepository>();

        while (true)
        {
            var claimed = await runs.TryClaimNextAsync("test-drain", TimeSpan.FromMinutes(1));

            if (claimed is null)
            {
                return;
            }

            await runs.FailAsync(claimed.Id, "test-drain", claimed.LeaseGeneration, "test.cleanup", "Test cleanup.");
        }
    }

    [Fact]
    public async Task AnalysisRunRepository_PersistsRunInputsResultsSummaryAndMetadata()
    {
        var graph = await CreateGraphAsync(2, "analysis-repo-persist");
        await DrainEligibleRunsAsync();
        var configuration = AnalysisConfiguration.Create(new PersianNlpOptions());
        var (run, inputs) = CreateRun(graph);

        using (var scope = _factory.Services.CreateScope())
        {
            var runs = scope.ServiceProvider.GetRequiredService<IAnalysisRunRepository>();
            await runs.AddAsync(run, inputs);

            var loaded = await runs.GetByIdAsync(graph.VersionId, run.Id);
            Assert.NotNull(loaded);
            Assert.Equal(AnalysisStatus.Pending, loaded.Status);
            Assert.Equal(graph.ProjectId, loaded.ProjectId);
            Assert.Equal(graph.DatasetId, loaded.DatasetId);
            Assert.Equal(graph.VersionId, loaded.DatasetVersionId);
            Assert.Equal(graph.VersionNumber, loaded.DatasetVersionNumber);
            Assert.Equal(graph.ContentRevision, loaded.ContentRevision);
            Assert.Equal(2, loaded.InputCount);
            Assert.Equal(graph.OwnerId, loaded.RequestedByUserId);
            Assert.Equal(configuration.Hash, loaded.ConfigurationHash);
            Assert.NotNull(AnalysisConfiguration.TryReadNormalization(loaded.ConfigurationSnapshot, loaded.ConfigurationHash));
            Assert.Null(await runs.GetByIdAsync(Guid.CreateVersion7(), run.Id));
            Assert.True(await runs.HasActiveRunAsync(graph.VersionId, AnalysisType.TextPreprocessing, configuration.Hash));

            var storedInputs = await runs.GetInputDocumentsAsync(run.Id);
            Assert.Equal(2, storedInputs.Count);
            Assert.Equal(inputs.Select(input => input.DatasetDocumentId), storedInputs.Select(input => input.DatasetDocumentId));
            Assert.Equal(inputs.Select(input => input.TextHash), storedInputs.Select(input => input.TextHash));
            Assert.Equal(new[] { 1, 2 }, storedInputs.Select(input => input.DocumentOrder).ToArray());

            var page = await runs.ListByVersionAsync(graph.VersionId, 1, 10);
            Assert.Equal(1, page.TotalCount);
            var summary = Assert.Single(page.Items);
            Assert.Equal(run.Id, summary.Id);
            Assert.Equal("Pending", summary.Status);
            Assert.Equal(configuration.Hash, summary.ConfigurationHash);
            var emptyPage = await runs.ListByVersionAsync(graph.VersionId, 2, 10);
            Assert.Equal(1, emptyPage.TotalCount);
            Assert.Empty(emptyPage.Items);

            var claimed = await runs.TryClaimNextAsync("worker-1", TimeSpan.FromMinutes(5));
            Assert.NotNull(claimed);
            Assert.Equal(run.Id, claimed.Id);
            Assert.Equal(AnalysisStatus.Processing, claimed.Status);
            Assert.Equal("worker-1", claimed.LockedBy);
            Assert.Equal(1, claimed.AttemptCount);
            Assert.NotNull(claimed.StartedAtUtc);
            Assert.NotNull(claimed.LockedUntilUtc);
            Assert.True(claimed.LockedUntilUtc > claimed.StartedAtUtc);

            Assert.Null(await runs.TryClaimNextAsync("worker-2", TimeSpan.FromMinutes(5)));

            Assert.True(await runs.RecordPipelineMetadataAsync(run.Id, "worker-1", claimed.LeaseGeneration, DefaultMetadata));
            Assert.True(await runs.RecordPipelineMetadataAsync(run.Id, "worker-1", claimed.LeaseGeneration, DefaultMetadata));

            var first = await runs.SaveDocumentResultAsync(
                run.Id,
                "worker-1",
                claimed.LeaseGeneration,
                CompletedResult(run.Id, graph.Documents[0], 1, Metrics(10, 2)),
                TimeSpan.FromMinutes(5));
            Assert.Equal(new AnalysisRunProgress(1, 0), first);

            var upserted = await runs.SaveDocumentResultAsync(
                run.Id,
                "worker-1",
                claimed.LeaseGeneration,
                CompletedResult(run.Id, graph.Documents[0], 1, Metrics(12, 3)),
                TimeSpan.FromMinutes(5));
            Assert.Equal(new AnalysisRunProgress(1, 0), upserted);

            var second = await runs.SaveDocumentResultAsync(
                run.Id,
                "worker-1",
                claimed.LeaseGeneration,
                CompletedResult(run.Id, graph.Documents[1], 2, Metrics(20, 4)),
                TimeSpan.FromMinutes(5));
            Assert.Equal(new AnalysisRunProgress(2, 0), second);

            Assert.True(await runs.CompleteAsync(
                run.Id,
                "worker-1",
                claimed.LeaseGeneration,
                DefaultMetadata.PipelineVersion,
                DefaultMetadata.ServiceVersion,
                "{\"schemaVersion\":\"1.0.0\"}",
                "1.0.0"));

            var completed = await runs.GetByIdAsync(graph.VersionId, run.Id);
            Assert.NotNull(completed);
            Assert.Equal(AnalysisStatus.Completed, completed.Status);
            Assert.Equal(2, completed.ProcessedCount);
            Assert.Equal(0, completed.FailedCount);
            Assert.Equal(DefaultMetadata.PipelineVersion, completed.PipelineVersion);
            Assert.Equal(DefaultMetadata.ServiceVersion, completed.ServiceVersion);
            Assert.Equal(DefaultMetadata.PythonConfigurationHash, completed.PythonConfigurationHash);
            Assert.Equal(DefaultMetadata.TokenizerImplementation, completed.TokenizerImplementation);
            Assert.Equal(DefaultMetadata.TokenizerVersion, completed.TokenizerVersion);
            Assert.Equal(DefaultMetadata.TokenizerAdapterVersion, completed.TokenizerAdapterVersion);
            Assert.Equal("1.0.0", completed.SummarySchemaVersion);
            Assert.NotNull(completed.OutputSummary);
            using (var summaryDocument = JsonDocument.Parse(completed.OutputSummary))
            {
                Assert.Equal("1.0.0", summaryDocument.RootElement.GetProperty("schemaVersion").GetString());
            }
            Assert.NotNull(completed.StartedAtUtc);
            Assert.NotNull(completed.CompletedAtUtc);
            Assert.True(completed.CompletedAtUtc >= completed.StartedAtUtc);
            Assert.Null(completed.FailedAtUtc);
            Assert.Null(completed.LockedBy);
            Assert.Null(completed.LockedUntilUtc);
            Assert.Equal(1, completed.AttemptCount);

            Assert.False(await runs.CompleteAsync(
                run.Id,
                "worker-1",
                claimed.LeaseGeneration,
                DefaultMetadata.PipelineVersion,
                DefaultMetadata.ServiceVersion,
                "{}",
                "1.0.0"));
            Assert.False(await runs.HasActiveRunAsync(graph.VersionId, AnalysisType.TextPreprocessing, configuration.Hash));

            var (replacement, replacementInputs) = CreateRun(graph);
            await runs.AddAsync(replacement, replacementInputs);

            var results = scope.ServiceProvider.GetRequiredService<IAnalysisDocumentResultRepository>();
            var resultPage = await results.ListAsync(run.Id, 1, 1);
            Assert.Equal(2, resultPage.TotalCount);
            Assert.Equal(1, resultPage.Items[0].DocumentOrder);
            var resultPageTwo = await results.ListAsync(run.Id, 2, 1);
            Assert.Equal(2, resultPageTwo.TotalCount);
            Assert.Equal(2, resultPageTwo.Items[0].DocumentOrder);

            var storedFirst = await results.GetAsync(run.Id, graph.Documents[0].Id);
            Assert.NotNull(storedFirst);
            Assert.Equal(AnalysisDocumentStatus.Completed, storedFirst.Status);
            Assert.Equal(12, storedFirst.RawCharacterCount);
            Assert.Equal(3, storedFirst.TokenCount);
            Assert.Equal(graph.Documents[0].TextHash, storedFirst.TextHash);

            var aggregates = await results.GetAggregatesAsync(run.Id);
            Assert.Equal(2, aggregates.CompletedDocumentCount);
            Assert.Equal(0, aggregates.FailedDocumentCount);
            Assert.Equal(32, aggregates.TotalRawCharacters);
            Assert.Equal(7, aggregates.TotalTokens);
        }

        using (var scope = _factory.Services.CreateScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<ZabanLabDbContext>();
            var duplicate = AnalysisDocumentResult.CreateCompleted(
                run.Id,
                graph.Documents[1].Id,
                graph.Documents[1].ExternalId,
                graph.Documents[1].TextHash,
                2,
                Metrics(20, 4));
            dbContext.AnalysisDocumentResults.Add(duplicate);

            var exception = await Assert.ThrowsAsync<DbUpdateException>(() => dbContext.SaveChangesAsync());
            Assert.True(exception.InnerException is PostgresException
            {
                SqlState: PostgresErrorCodes.UniqueViolation
            });
        }

        await DrainEligibleRunsAsync();
    }

    [Fact]
    public async Task AddAsync_RejectsActiveDuplicateOnly_AndAllowsAfterTerminalOrDifferentConfiguration()
    {
        var graph = await CreateGraphAsync(1, "analysis-repo-unique");
        await DrainEligibleRunsAsync();
        var defaultOptions = new PersianNlpOptions();
        var changedOptions = new PersianNlpOptions { DigitPolicy = "persian" };
        var (first, firstInputs) = CreateRun(graph, options: defaultOptions);

        using (var scope = _factory.Services.CreateScope())
        {
            var runs = scope.ServiceProvider.GetRequiredService<IAnalysisRunRepository>();
            await runs.AddAsync(first, firstInputs);

            var (duplicate, duplicateInputs) = CreateRun(graph, options: defaultOptions);
            await Assert.ThrowsAsync<ConflictException>(() => runs.AddAsync(duplicate, duplicateInputs));

            var claimed = await runs.TryClaimNextAsync("worker-1", TimeSpan.FromMinutes(1));
            Assert.NotNull(claimed);
            Assert.Equal(first.Id, claimed.Id);
            Assert.True(await runs.FailAsync(
                first.Id,
                "worker-1",
                claimed.LeaseGeneration,
                AnalysisFailureCodes.ExternalServiceFailed,
                "The AI service is unavailable."));

            var (second, secondInputs) = CreateRun(graph, options: defaultOptions);
            await runs.AddAsync(second, secondInputs);

            var (duplicateSecond, duplicateSecondInputs) = CreateRun(graph, options: defaultOptions);
            await Assert.ThrowsAsync<ConflictException>(() => runs.AddAsync(duplicateSecond, duplicateSecondInputs));

            var (different, differentInputs) = CreateRun(graph, options: changedOptions);
            await runs.AddAsync(different, differentInputs);

            Assert.True(await runs.HasActiveRunAsync(
                graph.VersionId,
                AnalysisType.TextPreprocessing,
                different.ConfigurationHash));

            var (badRun, badInputs) = CreateRun(graph, options: new PersianNlpOptions { LowercaseEnglish = true });
            var duplicateInputDocument = new[]
            {
                badInputs[0],
                new AnalysisRunInputDocument(badRun.Id, badInputs[0].DatasetDocumentId, badInputs[0].TextHash, 2)
            };
            await Assert.ThrowsAsync<DbUpdateException>(() => runs.AddAsync(badRun, duplicateInputDocument));
        }

        await DrainEligibleRunsAsync();
    }

    [Fact]
    public async Task LeaseOwnership_StaleWorkerCannotMutateExpiredOrReclaimedRun()
    {
        var graph = await CreateGraphAsync(2, "analysis-repo-lease");
        await DrainEligibleRunsAsync();
        var (run, inputs) = CreateRun(graph);

        using (var scope = _factory.Services.CreateScope())
        {
            var runs = scope.ServiceProvider.GetRequiredService<IAnalysisRunRepository>();
            await runs.AddAsync(run, inputs);

            var first = await runs.TryClaimNextAsync("worker-1", TimeSpan.FromSeconds(30));
            Assert.NotNull(first);
            Assert.Equal(run.Id, first.Id);
            Assert.Equal(AnalysisStatus.Processing, first.Status);
            Assert.Equal("worker-1", first.LockedBy);
            Assert.NotNull(first.StartedAtUtc);
            Assert.NotNull(first.LockedUntilUtc);
            Assert.Equal(1, first.AttemptCount);
            Assert.Equal(1, first.LeaseGeneration);

            Assert.Null(await runs.TryClaimNextAsync("worker-2", TimeSpan.FromSeconds(30)));

            await ExpireLeaseAsync(run.Id);

            Assert.Null(await runs.SaveDocumentResultAsync(
                run.Id,
                "worker-1",
                first.LeaseGeneration,
                CompletedResult(run.Id, graph.Documents[0], 1, Metrics()),
                TimeSpan.FromSeconds(30)));
            Assert.False(await runs.RecordPipelineMetadataAsync(run.Id, "worker-1", first.LeaseGeneration, DefaultMetadata));
            Assert.False(await runs.CompleteAsync(
                run.Id, "worker-1", first.LeaseGeneration, DefaultMetadata.PipelineVersion, DefaultMetadata.ServiceVersion, "{}", "1.0.0"));
            Assert.False(await runs.FailAsync(run.Id, "worker-1", first.LeaseGeneration, "code", "message"));
            Assert.False(await runs.ReleaseLeaseAsync(run.Id, "worker-1", first.LeaseGeneration));

            var reclaimed = await runs.TryClaimNextAsync("worker-2", TimeSpan.FromSeconds(30));
            Assert.NotNull(reclaimed);
            Assert.Equal(run.Id, reclaimed.Id);
            Assert.Equal("worker-2", reclaimed.LockedBy);
            Assert.Equal(first.StartedAtUtc, reclaimed.StartedAtUtc);
            Assert.Equal(2, reclaimed.AttemptCount);
            Assert.Equal(2, reclaimed.LeaseGeneration);
            Assert.True(reclaimed.LockedUntilUtc > first.LockedUntilUtc);

            Assert.True(await runs.RecordPipelineMetadataAsync(run.Id, "worker-2", reclaimed.LeaseGeneration, DefaultMetadata));
            var byWorker2 = await runs.SaveDocumentResultAsync(
                run.Id,
                "worker-2",
                reclaimed.LeaseGeneration,
                CompletedResult(run.Id, graph.Documents[0], 1, Metrics(12, 3)),
                TimeSpan.FromSeconds(30));
            Assert.Equal(new AnalysisRunProgress(1, 0), byWorker2);

            // A stale worker with the old token, and even the old token plus the new worker id,
            // must be rejected.
            Assert.Null(await runs.SaveDocumentResultAsync(
                run.Id,
                "worker-1",
                first.LeaseGeneration,
                CompletedResult(run.Id, graph.Documents[0], 1, Metrics(99, 9)),
                TimeSpan.FromSeconds(30)));
            Assert.Null(await runs.SaveDocumentResultAsync(
                run.Id,
                "worker-1",
                first.LeaseGeneration,
                CompletedResult(run.Id, graph.Documents[1], 2, Metrics()),
                TimeSpan.FromSeconds(30)));
            Assert.False(await runs.RecordPipelineMetadataAsync(
                run.Id,
                "worker-1",
                first.LeaseGeneration,
                DefaultMetadata with { PipelineVersion = "other" }));
            Assert.False(await runs.CompleteAsync(
                run.Id, "worker-1", first.LeaseGeneration, DefaultMetadata.PipelineVersion, DefaultMetadata.ServiceVersion, "{}", "1.0.0"));
            Assert.False(await runs.FailAsync(run.Id, "worker-1", first.LeaseGeneration, "code", "message"));
            Assert.False(await runs.ReleaseLeaseAsync(run.Id, "worker-1", first.LeaseGeneration));

            // Same worker id with the old token is also rejected by fencing.
            Assert.Null(await runs.SaveDocumentResultAsync(
                run.Id,
                "worker-2",
                first.LeaseGeneration,
                CompletedResult(run.Id, graph.Documents[1], 2, Metrics()),
                TimeSpan.FromSeconds(30)));
            Assert.False(await runs.CompleteAsync(
                run.Id, "worker-2", first.LeaseGeneration, DefaultMetadata.PipelineVersion, DefaultMetadata.ServiceVersion, "{}", "1.0.0"));
            Assert.False(await runs.FailAsync(run.Id, "worker-2", first.LeaseGeneration, "code", "message"));
            Assert.False(await runs.ReleaseLeaseAsync(run.Id, "worker-2", first.LeaseGeneration));

            var stored = await runs.GetByIdAsync(graph.VersionId, run.Id);
            Assert.NotNull(stored);
            Assert.Equal(AnalysisStatus.Processing, stored.Status);
            Assert.Equal("worker-2", stored.LockedBy);
            Assert.Equal(DefaultMetadata.PipelineVersion, stored.PipelineVersion);

            var results = scope.ServiceProvider.GetRequiredService<IAnalysisDocumentResultRepository>();
            var storedFirst = await results.GetAsync(run.Id, graph.Documents[0].Id);
            Assert.NotNull(storedFirst);
            Assert.Equal(12, storedFirst.RawCharacterCount);
            Assert.Equal(3, storedFirst.TokenCount);
            Assert.Null(await results.GetAsync(run.Id, graph.Documents[1].Id));

            var released = await runs.ReleaseLeaseAsync(run.Id, "worker-2", reclaimed.LeaseGeneration);
            Assert.True(released);
            var releasedRun = await runs.GetByIdAsync(graph.VersionId, run.Id);
            Assert.NotNull(releasedRun);
            Assert.Equal(AnalysisStatus.Pending, releasedRun.Status);
            Assert.Null(releasedRun.LockedBy);
            Assert.Null(releasedRun.LockedUntilUtc);
            Assert.Null(releasedRun.StartedAtUtc);
            Assert.Equal(2, releasedRun.AttemptCount);
            Assert.Equal(DefaultMetadata.PipelineVersion, releasedRun.PipelineVersion);
        }

        await DrainEligibleRunsAsync();
    }

    [Fact]
    public async Task WorkerLeaseExpiry_RecoversCrashedWorkAndRetainsMetadataWithoutDuplicates()
    {
        var graph = await CreateGraphAsync(2, "analysis-repo-recovery");
        await DrainEligibleRunsAsync();
        var (run, inputs) = CreateRun(graph);

        using (var scope = _factory.Services.CreateScope())
        {
            var runs = scope.ServiceProvider.GetRequiredService<IAnalysisRunRepository>();
            await runs.AddAsync(run, inputs);

            var claimed = await runs.TryClaimNextAsync("worker-1", TimeSpan.FromSeconds(30));
            Assert.NotNull(claimed);
            Assert.True(await runs.RecordPipelineMetadataAsync(run.Id, "worker-1", claimed.LeaseGeneration, DefaultMetadata));

            var saved = await runs.SaveDocumentResultAsync(
                run.Id,
                "worker-1",
                claimed.LeaseGeneration,
                CompletedResult(run.Id, graph.Documents[0], 1, Metrics(10, 2)),
                TimeSpan.FromSeconds(30));
            Assert.Equal(new AnalysisRunProgress(1, 0), saved);

            await ExpireLeaseAsync(run.Id);

            var reclaimed = await runs.TryClaimNextAsync("worker-2", TimeSpan.FromSeconds(30));
            Assert.NotNull(reclaimed);
            Assert.Equal(run.Id, reclaimed.Id);
            Assert.Equal("worker-2", reclaimed.LockedBy);
            Assert.Equal(2, reclaimed.AttemptCount);
            Assert.Equal(2, reclaimed.LeaseGeneration);
            Assert.Equal(DefaultMetadata.PipelineVersion, reclaimed.PipelineVersion);
            Assert.Equal(DefaultMetadata.PythonConfigurationHash, reclaimed.PythonConfigurationHash);
            Assert.Equal(DefaultMetadata.TokenizerImplementation, reclaimed.TokenizerImplementation);
            Assert.Equal(DefaultMetadata.TokenizerVersion, reclaimed.TokenizerVersion);
            Assert.Equal(DefaultMetadata.TokenizerAdapterVersion, reclaimed.TokenizerAdapterVersion);

            var repeated = await runs.SaveDocumentResultAsync(
                run.Id,
                "worker-2",
                reclaimed.LeaseGeneration,
                CompletedResult(run.Id, graph.Documents[0], 1, Metrics(99, 9)),
                TimeSpan.FromSeconds(30));
            Assert.Equal(new AnalysisRunProgress(1, 0), repeated);

            var second = await runs.SaveDocumentResultAsync(
                run.Id,
                "worker-2",
                reclaimed.LeaseGeneration,
                CompletedResult(run.Id, graph.Documents[1], 2, Metrics(20, 4)),
                TimeSpan.FromSeconds(30));
            Assert.Equal(new AnalysisRunProgress(2, 0), second);

            Assert.True(await runs.CompleteAsync(
                run.Id,
                "worker-2",
                reclaimed.LeaseGeneration,
                DefaultMetadata.PipelineVersion,
                DefaultMetadata.ServiceVersion,
                "{\"schemaVersion\":\"1.0.0\"}",
                "1.0.0"));

            var completed = await runs.GetByIdAsync(graph.VersionId, run.Id);
            Assert.NotNull(completed);
            Assert.Equal(AnalysisStatus.Completed, completed.Status);
            Assert.Equal(2, completed.ProcessedCount);
            Assert.Equal(0, completed.FailedCount);
            Assert.Equal(2, completed.AttemptCount);
            Assert.Equal(DefaultMetadata.PipelineVersion, completed.PipelineVersion);
            Assert.Equal(DefaultMetadata.PythonConfigurationHash, completed.PythonConfigurationHash);
            Assert.Equal(DefaultMetadata.TokenizerVersion, completed.TokenizerVersion);

            var results = scope.ServiceProvider.GetRequiredService<IAnalysisDocumentResultRepository>();
            var page = await results.ListAsync(run.Id, 1, 10);
            Assert.Equal(2, page.TotalCount);
            Assert.Equal(2, page.Items.Count);
            Assert.Equal(new[] { 1, 2 }, page.Items.Select(item => item.DocumentOrder).ToArray());

            var firstStored = await results.GetAsync(run.Id, graph.Documents[0].Id);
            Assert.NotNull(firstStored);
            Assert.Equal(99, firstStored.RawCharacterCount);
            Assert.Equal(9, firstStored.TokenCount);
        }
    }

    [Fact]
    public async Task ResultRowsAreAuthoritative_TransitionsWorkAndCompleteRequiresAllCompleted()
    {
        var graph = await CreateGraphAsync(2, "analysis-repo-transitions");
        await DrainEligibleRunsAsync();
        var (run, inputs) = CreateRun(graph);

        using var scope = _factory.Services.CreateScope();
        var runs = scope.ServiceProvider.GetRequiredService<IAnalysisRunRepository>();
        await runs.AddAsync(run, inputs);
        var claimed = await runs.TryClaimNextAsync("worker-1", TimeSpan.FromMinutes(5));
        Assert.NotNull(claimed);
        Assert.True(await runs.RecordPipelineMetadataAsync(run.Id, "worker-1", claimed.LeaseGeneration, DefaultMetadata));

        var failed = await runs.SaveDocumentResultAsync(
            run.Id,
            "worker-1",
            claimed.LeaseGeneration,
            FailedResult(run.Id, graph.Documents[0], 1),
            TimeSpan.FromMinutes(5));
        Assert.Equal(new AnalysisRunProgress(0, 1), failed);

        var fixedResult = await runs.SaveDocumentResultAsync(
            run.Id,
            "worker-1",
            claimed.LeaseGeneration,
            CompletedResult(run.Id, graph.Documents[0], 1, Metrics(10, 2)),
            TimeSpan.FromMinutes(5));
        Assert.Equal(new AnalysisRunProgress(1, 0), fixedResult);

        await Assert.ThrowsAsync<AnalysisResultIntegrityException>(() =>
            runs.CompleteAsync(
                run.Id,
                "worker-1",
                claimed.LeaseGeneration,
                DefaultMetadata.PipelineVersion,
                DefaultMetadata.ServiceVersion,
                "{}",
                "1.0.0"));

        var secondCompleted = await runs.SaveDocumentResultAsync(
            run.Id,
            "worker-1",
            claimed.LeaseGeneration,
            CompletedResult(run.Id, graph.Documents[1], 2, Metrics(20, 4)),
            TimeSpan.FromMinutes(5));
        Assert.Equal(new AnalysisRunProgress(2, 0), secondCompleted);

        var secondFailed = await runs.SaveDocumentResultAsync(
            run.Id,
            "worker-1",
            claimed.LeaseGeneration,
            FailedResult(run.Id, graph.Documents[1], 2),
            TimeSpan.FromMinutes(5));
        Assert.Equal(new AnalysisRunProgress(1, 1), secondFailed);

        await Assert.ThrowsAsync<AnalysisResultIntegrityException>(() =>
            runs.CompleteAsync(
                run.Id,
                "worker-1",
                claimed.LeaseGeneration,
                DefaultMetadata.PipelineVersion,
                DefaultMetadata.ServiceVersion,
                "{}",
                "1.0.0"));

        var secondFixed = await runs.SaveDocumentResultAsync(
            run.Id,
            "worker-1",
            claimed.LeaseGeneration,
            CompletedResult(run.Id, graph.Documents[1], 2, Metrics(20, 4)),
            TimeSpan.FromMinutes(5));
        Assert.Equal(new AnalysisRunProgress(2, 0), secondFixed);

        var inProgress = await runs.GetByIdAsync(graph.VersionId, run.Id);
        Assert.NotNull(inProgress);
        Assert.Equal(AnalysisStatus.Processing, inProgress.Status);
        Assert.NotNull(inProgress.LockedBy);

        Assert.True(await runs.CompleteAsync(
            run.Id,
            "worker-1",
            claimed.LeaseGeneration,
            DefaultMetadata.PipelineVersion,
            DefaultMetadata.ServiceVersion,
            "{}",
            "1.0.0"));
        var completed = await runs.GetByIdAsync(graph.VersionId, run.Id);
        Assert.NotNull(completed);
        Assert.Equal(AnalysisStatus.Completed, completed.Status);
        Assert.Equal(2, completed.ProcessedCount);
        Assert.Equal(0, completed.FailedCount);
    }

    [Fact]
    public async Task ProcessNext_RecoveryWithPersistedMetadata_CompletesWithoutDuplicates()
    {
        var graph = await CreateGraphAsync(3, "analysis-repo-processor-recovery");
        await DrainEligibleRunsAsync();
        var (run, inputs) = CreateRun(graph);
        var nlpClient = new FakeAnalysisWorkerNlpClient
        {
            ProcessHandler = (request, _) => Task.FromResult(
                FakeAnalysisWorkerNlpClient.BuildDefault(
                    request,
                    DefaultMetadata.PipelineVersion,
                    DefaultMetadata.ServiceVersion,
                    DefaultMetadata.PythonConfigurationHash))
        };

        using var scope = _factory.Services.CreateScope();
        var runs = scope.ServiceProvider.GetRequiredService<IAnalysisRunRepository>();
        var results = scope.ServiceProvider.GetRequiredService<IAnalysisDocumentResultRepository>();
        var documents = scope.ServiceProvider.GetRequiredService<IDatasetDocumentRepository>();
        var versions = scope.ServiceProvider.GetRequiredService<IDatasetVersionRepository>();

        await runs.AddAsync(run, inputs);
        var claimed = await runs.TryClaimNextAsync("dead-worker", TimeSpan.FromSeconds(30));
        Assert.NotNull(claimed);
        Assert.True(await runs.RecordPipelineMetadataAsync(run.Id, "dead-worker", claimed.LeaseGeneration, DefaultMetadata));
        var firstSaved = await runs.SaveDocumentResultAsync(
            run.Id,
            "dead-worker",
            claimed.LeaseGeneration,
            CompletedResult(run.Id, graph.Documents[0], 1, Metrics(11, 2)),
            TimeSpan.FromSeconds(30));
        Assert.Equal(new AnalysisRunProgress(1, 0), firstSaved);

        await ExpireLeaseAsync(run.Id);

        var processor = new AnalysisRunProcessor(
            runs,
            results,
            documents,
            versions,
            nlpClient,
            Options.Create(new AnalysisWorkerOptions
            {
                Enabled = true,
                WorkerId = "recovery-worker",
                ChunkSize = 1,
                LeaseSeconds = 120
            }),
            NullLogger<AnalysisRunProcessor>.Instance);

        var processed = await processor.ProcessNextAsync(CancellationToken.None);

        Assert.True(processed);
        var completed = await runs.GetByIdAsync(graph.VersionId, run.Id);
        Assert.NotNull(completed);
        Assert.Equal(AnalysisStatus.Completed, completed.Status);
        Assert.Equal(2, completed.AttemptCount);
        Assert.Equal(3, completed.ProcessedCount);
        Assert.Equal(0, completed.FailedCount);
        Assert.Equal(DefaultMetadata.PipelineVersion, completed.PipelineVersion);
        Assert.Equal(DefaultMetadata.ServiceVersion, completed.ServiceVersion);
        Assert.Equal(DefaultMetadata.PythonConfigurationHash, completed.PythonConfigurationHash);
        Assert.Equal(DefaultMetadata.TokenizerImplementation, completed.TokenizerImplementation);
        Assert.Equal(DefaultMetadata.TokenizerVersion, completed.TokenizerVersion);
        Assert.Equal(DefaultMetadata.TokenizerAdapterVersion, completed.TokenizerAdapterVersion);
        Assert.Equal(DefaultMetadata.PipelineVersion, completed.PipelineVersion);

        var storedResults = await results.ListAsync(run.Id, 1, 10);
        Assert.Equal(3, storedResults.TotalCount);
        Assert.Equal(new[] { 1, 2, 3 }, storedResults.Items.Select(item => item.DocumentOrder).ToArray());
        Assert.Equal(3, storedResults.Items.Select(item => item.DatasetDocumentId).Distinct().Count());
        Assert.All(storedResults.Items, item => Assert.Equal("Completed", item.Status.ToString()));
        Assert.Equal(2, nlpClient.ProcessCallCount);
        var recoveredFirst = await results.GetAsync(run.Id, graph.Documents[0].Id);
        Assert.NotNull(recoveredFirst);
        Assert.Equal(11, recoveredFirst.RawCharacterCount);
        Assert.Equal(2, recoveredFirst.TokenCount);
    }

    [Fact]
    public async Task ProcessNext_CancellationAfterMetadataAndPartialResult_IsRecoverable()
    {
        var graph = await CreateGraphAsync(2, "analysis-repo-processor-cancel");
        await DrainEligibleRunsAsync();
        var (run, inputs) = CreateRun(graph);
        var nlpClient = new FakeAnalysisWorkerNlpClient();
        var secondCallStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        nlpClient.ProcessHandler = async (request, cancellationToken) =>
        {
            if (Interlocked.Increment(ref calls) == 2)
            {
                secondCallStarted.TrySetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            return FakeAnalysisWorkerNlpClient.BuildDefault(request);
        };

        using var scope = _factory.Services.CreateScope();
        var runs = scope.ServiceProvider.GetRequiredService<IAnalysisRunRepository>();
        var results = scope.ServiceProvider.GetRequiredService<IAnalysisDocumentResultRepository>();
        var documents = scope.ServiceProvider.GetRequiredService<IDatasetDocumentRepository>();
        var versions = scope.ServiceProvider.GetRequiredService<IDatasetVersionRepository>();
        await runs.AddAsync(run, inputs);

        var processor = new AnalysisRunProcessor(
            runs,
            results,
            documents,
            versions,
            nlpClient,
            Options.Create(new AnalysisWorkerOptions
            {
                Enabled = true,
                WorkerId = "cancel-worker",
                ChunkSize = 1,
                LeaseSeconds = 120
            }),
            NullLogger<AnalysisRunProcessor>.Instance);

        using var cancellation = new CancellationTokenSource();
        var processing = Task.Run(() => processor.ProcessNextAsync(cancellation.Token));
        await secondCallStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => processing);

        var pending = await runs.GetByIdAsync(graph.VersionId, run.Id);
        Assert.NotNull(pending);
        Assert.Equal(AnalysisStatus.Pending, pending.Status);
        Assert.Null(pending.LockedBy);
        Assert.Equal("persian_standard-1.0.0", pending.PipelineVersion);
        Assert.Equal("python-integration-configuration-hash", pending.PythonConfigurationHash);
        var partialResults = await results.ListAsync(run.Id, 1, 10);
        Assert.Equal(1, partialResults.TotalCount);

        nlpClient.ProcessHandler = (request, _) =>
            Task.FromResult(FakeAnalysisWorkerNlpClient.BuildDefault(request));
        var recoveryProcessor = new AnalysisRunProcessor(
            runs,
            results,
            documents,
            versions,
            nlpClient,
            Options.Create(new AnalysisWorkerOptions
            {
                Enabled = true,
                WorkerId = "recovery-worker",
                ChunkSize = 1,
                LeaseSeconds = 120
            }),
            NullLogger<AnalysisRunProcessor>.Instance);

        Assert.True(await recoveryProcessor.ProcessNextAsync(CancellationToken.None));
        var completed = await runs.GetByIdAsync(graph.VersionId, run.Id);
        Assert.NotNull(completed);
        Assert.Equal(AnalysisStatus.Completed, completed.Status);
        Assert.Equal(2, completed.AttemptCount);
        Assert.Equal(2, completed.ProcessedCount);
        var finalResults = await results.ListAsync(run.Id, 1, 10);
        Assert.Equal(2, finalResults.TotalCount);
        Assert.Equal(new[] { 1, 2 }, finalResults.Items.Select(item => item.DocumentOrder).ToArray());
    }

    [Theory]
    [InlineData("replacement")]
    [InlineData("reorder")]
    [InlineData("content")]
    [InlineData("missing")]
    [InlineData("additional")]
    [InlineData("revision")]
    public async Task ProcessNext_InputSnapshotMismatch_FailsWithInputChanged(string mutation)
    {
        var graph = await CreateGraphAsync(2, $"analysis-repo-snapshot-{mutation}");
        await DrainEligibleRunsAsync();
        var (run, inputs) = CreateRun(graph);
        var nlpClient = new FakeAnalysisWorkerNlpClient();

        using var scope = _factory.Services.CreateScope();
        var runs = scope.ServiceProvider.GetRequiredService<IAnalysisRunRepository>();
        var results = scope.ServiceProvider.GetRequiredService<IAnalysisDocumentResultRepository>();
        var documents = scope.ServiceProvider.GetRequiredService<IDatasetDocumentRepository>();
        var versions = scope.ServiceProvider.GetRequiredService<IDatasetVersionRepository>();
        var dbContext = scope.ServiceProvider.GetRequiredService<ZabanLabDbContext>();
        await runs.AddAsync(run, inputs);

        var first = graph.Documents[0];
        var second = graph.Documents[1];

        switch (mutation)
        {
            case "replacement":
                var old = await dbContext.DatasetDocuments.FirstAsync(document => document.Id == second.Id);
                dbContext.DatasetDocuments.Remove(old);
                dbContext.DatasetDocuments.Add(DatasetDocument.Create(
                    graph.VersionId,
                    "متن جایگزین برای تحلیل",
                    "doc-replacement",
                    "Replacement"));
                await dbContext.SaveChangesAsync();
                break;
            case "reorder":
                await dbContext.Database.ExecuteSqlInterpolatedAsync($"""
                    UPDATE dataset_documents
                    SET "CreatedAtUtc" = clock_timestamp() + interval '1 day'
                    WHERE "Id" = {first.Id}
                    """);
                await dbContext.Database.ExecuteSqlInterpolatedAsync($"""
                    UPDATE dataset_documents
                    SET "CreatedAtUtc" = clock_timestamp() - interval '1 day'
                    WHERE "Id" = {second.Id}
                    """);
                break;
            case "content":
                await dbContext.Database.ExecuteSqlInterpolatedAsync($"""
                    UPDATE dataset_documents
                    SET "TextHash" = {new string('f', 64)}
                    WHERE "Id" = {second.Id}
                    """);
                break;
            case "missing":
                await dbContext.Database.ExecuteSqlInterpolatedAsync($"""
                    DELETE FROM dataset_documents WHERE "Id" = {second.Id}
                    """);
                break;
            case "additional":
                dbContext.DatasetDocuments.Add(DatasetDocument.Create(
                    graph.VersionId,
                    "متن اضافی برای تحلیل",
                    "doc-extra",
                    "Extra"));
                await dbContext.SaveChangesAsync();
                break;
            case "revision":
                await dbContext.Database.ExecuteSqlInterpolatedAsync($"""
                    UPDATE dataset_versions
                    SET "ContentRevision" = "ContentRevision" + 1
                    WHERE "Id" = {graph.VersionId}
                    """);
                break;
        }

        var processor = new AnalysisRunProcessor(
            runs,
            results,
            documents,
            versions,
            nlpClient,
            Options.Create(new AnalysisWorkerOptions
            {
                Enabled = true,
                WorkerId = "snapshot-worker",
                ChunkSize = 2,
                LeaseSeconds = 120
            }),
            NullLogger<AnalysisRunProcessor>.Instance);

        Assert.True(await processor.ProcessNextAsync(CancellationToken.None));

        var failed = await runs.GetByIdAsync(graph.VersionId, run.Id);
        Assert.NotNull(failed);
        Assert.Equal(AnalysisStatus.Failed, failed.Status);
        Assert.Equal(AnalysisFailureCodes.InputChanged, failed.ErrorCode);
        Assert.Equal(0, nlpClient.ProcessCallCount);
        using var verifyScope = _factory.Services.CreateScope();
        var verifyResults = verifyScope.ServiceProvider.GetRequiredService<IAnalysisDocumentResultRepository>();
        Assert.Equal(0, (await verifyResults.ListAsync(run.Id, 1, 10)).TotalCount);
    }

    [Fact]
    public async Task Complete_RevalidatesCurrentInputSnapshotBeforeSuccess()
    {
        var graph = await CreateGraphAsync(2, "analysis-repo-complete-snapshot");
        await DrainEligibleRunsAsync();
        var (run, inputs) = CreateRun(graph);

        using var scope = _factory.Services.CreateScope();
        var runs = scope.ServiceProvider.GetRequiredService<IAnalysisRunRepository>();
        var dbContext = scope.ServiceProvider.GetRequiredService<ZabanLabDbContext>();
        await runs.AddAsync(run, inputs);
        var claimed = await runs.TryClaimNextAsync("worker-1", TimeSpan.FromMinutes(5));
        Assert.NotNull(claimed);
        Assert.True(await runs.RecordPipelineMetadataAsync(run.Id, "worker-1", claimed.LeaseGeneration, DefaultMetadata));
        Assert.Equal(new AnalysisRunProgress(1, 0), await runs.SaveDocumentResultAsync(
            run.Id, "worker-1", claimed.LeaseGeneration, CompletedResult(run.Id, graph.Documents[0], 1, Metrics()), TimeSpan.FromMinutes(5)));
        Assert.Equal(new AnalysisRunProgress(2, 0), await runs.SaveDocumentResultAsync(
            run.Id, "worker-1", claimed.LeaseGeneration, CompletedResult(run.Id, graph.Documents[1], 2, Metrics()), TimeSpan.FromMinutes(5)));

        await dbContext.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE dataset_documents
            SET "TextHash" = {new string('e', 64)}
            WHERE "Id" = {graph.Documents[1].Id}
            """);

        await Assert.ThrowsAsync<AnalysisIntegrityException>(() =>
            runs.CompleteAsync(
                run.Id,
                "worker-1",
                claimed.LeaseGeneration,
                DefaultMetadata.PipelineVersion,
                DefaultMetadata.ServiceVersion,
                "{}",
                "1.0.0"));

        var stillProcessing = await runs.GetByIdAsync(graph.VersionId, run.Id);
        Assert.NotNull(stillProcessing);
        Assert.Equal(AnalysisStatus.Processing, stillProcessing.Status);
        Assert.Null(stillProcessing.CompletedAtUtc);
    }

    [Fact]
    public async Task ProcessNext_PartiallyPersistedMetadata_FailsWithInvalidMetadata()
    {
        var graph = await CreateGraphAsync(1, "analysis-repo-partial-metadata");
        await DrainEligibleRunsAsync();
        var (run, inputs) = CreateRun(graph);
        var nlpClient = new FakeAnalysisWorkerNlpClient();

        using var scope = _factory.Services.CreateScope();
        var runs = scope.ServiceProvider.GetRequiredService<IAnalysisRunRepository>();
        var results = scope.ServiceProvider.GetRequiredService<IAnalysisDocumentResultRepository>();
        var documents = scope.ServiceProvider.GetRequiredService<IDatasetDocumentRepository>();
        var versions = scope.ServiceProvider.GetRequiredService<IDatasetVersionRepository>();
        await runs.AddAsync(run, inputs);
        var claimed = await runs.TryClaimNextAsync("worker-1", TimeSpan.FromMinutes(5));
        Assert.NotNull(claimed);
        Assert.True(await runs.RecordPipelineMetadataAsync(run.Id, "worker-1", claimed.LeaseGeneration, DefaultMetadata));

        await ExecuteSqlAsync($"""
            UPDATE analysis_runs
            SET "TokenizerVersion" = NULL
            WHERE "Id" = {run.Id}
            """);
        Assert.True(await runs.ReleaseLeaseAsync(run.Id, "worker-1", claimed.LeaseGeneration));

        var processor = new AnalysisRunProcessor(
            runs,
            results,
            documents,
            versions,
            nlpClient,
            Options.Create(new AnalysisWorkerOptions
            {
                Enabled = true,
                WorkerId = "metadata-worker",
                ChunkSize = 1,
                LeaseSeconds = 120
            }),
            NullLogger<AnalysisRunProcessor>.Instance);

        Assert.True(await processor.ProcessNextAsync(CancellationToken.None));
        var failed = await runs.GetByIdAsync(graph.VersionId, run.Id);
        Assert.NotNull(failed);
        Assert.Equal(AnalysisStatus.Failed, failed.Status);
        Assert.Equal(AnalysisFailureCodes.InvalidMetadata, failed.ErrorCode);
        Assert.Equal(0, nlpClient.ProcessCallCount);
    }

    [Fact]
    public async Task ConcurrentWorkers_ExactlyOneClaimsTheRun()
    {
        var graph = await CreateGraphAsync(1, "analysis-repo-concurrent");
        await DrainEligibleRunsAsync();
        var (run, inputs) = CreateRun(graph);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        using (var scope = _factory.Services.CreateScope())
        {
            var runs = scope.ServiceProvider.GetRequiredService<IAnalysisRunRepository>();
            await runs.AddAsync(run, inputs);
        }

        async Task<AnalysisRun?> ClaimAsync(string workerId)
        {
            await gate.Task;
            using var scope = _factory.Services.CreateScope();
            var runs = scope.ServiceProvider.GetRequiredService<IAnalysisRunRepository>();
            return await runs.TryClaimNextAsync(workerId, TimeSpan.FromSeconds(30));
        }

        var claimsTask = Task.WhenAll(
            ClaimAsync("worker-a"),
            ClaimAsync("worker-b"),
            ClaimAsync("worker-c"),
            ClaimAsync("worker-d"));
        gate.SetResult();
        var claims = await claimsTask;

        var claimed = Assert.Single(claims, claim => claim is not null);
        Assert.NotNull(claimed);
        Assert.Equal(run.Id, claimed!.Id);
        Assert.Equal(AnalysisStatus.Processing, claimed.Status);
        Assert.Equal(3, claims.Count(claim => claim is null));
        Assert.Equal(1, claimed.AttemptCount);

        using (var scope = _factory.Services.CreateScope())
        {
            var runs = scope.ServiceProvider.GetRequiredService<IAnalysisRunRepository>();
            Assert.True(await runs.FailAsync(
                run.Id,
                claimed.LockedBy!,
                claimed.LeaseGeneration,
                "test.cleanup",
                "Test cleanup."));
        }
    }

    [Fact]
    public async Task ConcurrentClaim_WhileRowLocked_SkipsLockedRowAndNeverDoubleClaims()
    {
        var graph = await CreateGraphAsync(1, "analysis-repo-locked-row");
        await DrainEligibleRunsAsync();
        var (run, inputs) = CreateRun(graph);

        using (var scope = _factory.Services.CreateScope())
        {
            var runs = scope.ServiceProvider.GetRequiredService<IAnalysisRunRepository>();
            await runs.AddAsync(run, inputs);
        }

        using var lockingScope = _factory.Services.CreateScope();
        var lockingDb = lockingScope.ServiceProvider.GetRequiredService<ZabanLabDbContext>();
        await using var transaction = await lockingDb.Database.BeginTransactionAsync();
        await lockingDb.Database.ExecuteSqlInterpolatedAsync($"""
            SELECT 1 FROM analysis_runs WHERE "Id" = {run.Id} FOR UPDATE
            """);

        using (var scope = _factory.Services.CreateScope())
        {
            var runs = scope.ServiceProvider.GetRequiredService<IAnalysisRunRepository>();
            Assert.Null(await runs.TryClaimNextAsync("worker-blocked", TimeSpan.FromSeconds(30)));
        }

        await transaction.CommitAsync();

        using (var scope = _factory.Services.CreateScope())
        {
            var runs = scope.ServiceProvider.GetRequiredService<IAnalysisRunRepository>();
            var claimed = await runs.TryClaimNextAsync("worker-after-lock", TimeSpan.FromSeconds(30));
            Assert.NotNull(claimed);
            Assert.Equal(run.Id, claimed!.Id);
            Assert.Equal("worker-after-lock", claimed.LockedBy);
            Assert.True(await runs.FailAsync(
                run.Id,
                "worker-after-lock",
                claimed!.LeaseGeneration,
                "test.cleanup",
                "Test cleanup."));
        }
    }

    [Fact]
    public async Task LeaseFencing_SameWorkerIdWithOldGenerationIsRejectedForEveryOperation()
    {
        var graph = await CreateGraphAsync(2, "analysis-repo-fencing");
        await DrainEligibleRunsAsync();
        var (run, inputs) = CreateRun(graph);

        using var scope = _factory.Services.CreateScope();
        var runs = scope.ServiceProvider.GetRequiredService<IAnalysisRunRepository>();
        await runs.AddAsync(run, inputs);

        var first = await runs.TryClaimNextAsync("shared-worker", TimeSpan.FromSeconds(30));
        Assert.NotNull(first);
        Assert.Equal(1, first.LeaseGeneration);

        await ExpireLeaseAsync(run.Id);
        var reclaimed = await runs.TryClaimNextAsync("shared-worker", TimeSpan.FromSeconds(30));
        Assert.NotNull(reclaimed);
        Assert.Equal(2, reclaimed.LeaseGeneration);
        Assert.True(reclaimed.LeaseGeneration > first.LeaseGeneration);

        Assert.Null(await runs.SaveDocumentResultAsync(
            run.Id,
            "shared-worker",
            first.LeaseGeneration,
            CompletedResult(run.Id, graph.Documents[0], 1, Metrics()),
            TimeSpan.FromSeconds(30)));
        Assert.False(await runs.RecordPipelineMetadataAsync(
            run.Id, "shared-worker", first.LeaseGeneration, DefaultMetadata));
        Assert.False(await runs.CompleteAsync(
            run.Id,
            "shared-worker",
            first.LeaseGeneration,
            DefaultMetadata.PipelineVersion,
            DefaultMetadata.ServiceVersion,
            "{}",
            "1.0.0"));
        Assert.False(await runs.FailAsync(
            run.Id, "shared-worker", first.LeaseGeneration, "code", "message"));
        Assert.False(await runs.ReleaseLeaseAsync(
            run.Id, "shared-worker", first.LeaseGeneration));

        var stored = await runs.GetByIdAsync(graph.VersionId, run.Id);
        Assert.NotNull(stored);
        Assert.Equal(AnalysisStatus.Processing, stored.Status);
        Assert.Equal("shared-worker", stored.LockedBy);
        Assert.Equal(2, stored.LeaseGeneration);

        Assert.True(await runs.RecordPipelineMetadataAsync(
            run.Id, "shared-worker", reclaimed.LeaseGeneration, DefaultMetadata));
        Assert.Equal(new AnalysisRunProgress(1, 0), await runs.SaveDocumentResultAsync(
            run.Id,
            "shared-worker",
            reclaimed.LeaseGeneration,
            CompletedResult(run.Id, graph.Documents[0], 1, Metrics(10, 2)),
            TimeSpan.FromSeconds(30)));
        Assert.Equal(new AnalysisRunProgress(2, 0), await runs.SaveDocumentResultAsync(
            run.Id,
            "shared-worker",
            reclaimed.LeaseGeneration,
            CompletedResult(run.Id, graph.Documents[1], 2, Metrics(20, 4)),
            TimeSpan.FromSeconds(30)));
        Assert.True(await runs.CompleteAsync(
            run.Id,
            "shared-worker",
            reclaimed.LeaseGeneration,
            DefaultMetadata.PipelineVersion,
            DefaultMetadata.ServiceVersion,
            "{}",
            "1.0.0"));

        var completed = await runs.GetByIdAsync(graph.VersionId, run.Id);
        Assert.NotNull(completed);
        Assert.Equal(AnalysisStatus.Completed, completed.Status);
        Assert.Equal(2, completed.LeaseGeneration);
        Assert.Equal(2, completed.ProcessedCount);
        Assert.Equal(0, completed.FailedCount);
    }

    [Fact]
    public async Task SaveDocumentResult_RejectsResultFromAnotherRun()
    {
        var graph = await CreateGraphAsync(1, "analysis-repo-runid");
        await DrainEligibleRunsAsync();
        var (run, inputs) = CreateRun(graph);

        using var scope = _factory.Services.CreateScope();
        var runs = scope.ServiceProvider.GetRequiredService<IAnalysisRunRepository>();
        var results = scope.ServiceProvider.GetRequiredService<IAnalysisDocumentResultRepository>();
        await runs.AddAsync(run, inputs);
        var claimed = await runs.TryClaimNextAsync("worker-1", TimeSpan.FromSeconds(30));
        Assert.NotNull(claimed);

        var foreign = CompletedResult(
            Guid.CreateVersion7(),
            graph.Documents[0],
            1,
            Metrics());

        await Assert.ThrowsAsync<AnalysisIntegrityException>(() =>
            runs.SaveDocumentResultAsync(
                run.Id,
                "worker-1",
                claimed.LeaseGeneration,
                foreign,
                TimeSpan.FromSeconds(30)));

        Assert.Equal(0, (await results.ListAsync(run.Id, 1, 10)).TotalCount);
        Assert.True(await runs.FailAsync(
            run.Id, "worker-1", claimed.LeaseGeneration, "test.cleanup", "Test cleanup."));
    }

    [Fact]
    public async Task ProcessNext_LegacyPendingRunWithoutInputSnapshot_IsBackfilledAndCompleted()
    {
        var graph = await CreateGraphAsync(2, "analysis-legacy-pending");
        await DrainEligibleRunsAsync();
        var (run, _) = CreateRun(graph);
        var nlpClient = new FakeAnalysisWorkerNlpClient();

        using var scope = _factory.Services.CreateScope();
        var runs = scope.ServiceProvider.GetRequiredService<IAnalysisRunRepository>();
        var results = scope.ServiceProvider.GetRequiredService<IAnalysisDocumentResultRepository>();
        var documents = scope.ServiceProvider.GetRequiredService<IDatasetDocumentRepository>();
        var versions = scope.ServiceProvider.GetRequiredService<IDatasetVersionRepository>();
        await runs.AddAsync(run, Array.Empty<AnalysisRunInputDocument>());

        var processor = CreateProcessor(runs, results, documents, versions, nlpClient, "legacy-worker");
        Assert.True(await processor.ProcessNextAsync(CancellationToken.None));

        var completed = await runs.GetByIdAsync(graph.VersionId, run.Id);
        Assert.NotNull(completed);
        Assert.Equal(AnalysisStatus.Completed, completed.Status);
        Assert.Equal(2, completed.ProcessedCount);
        Assert.Equal(0, completed.FailedCount);
        Assert.Equal(2, (await runs.GetInputDocumentsAsync(run.Id)).Count);
        Assert.Equal(2, (await results.ListAsync(run.Id, 1, 10)).TotalCount);
        Assert.Equal(2, nlpClient.ProcessCallCount);
    }

    [Fact]
    public async Task ProcessNext_LegacyExpiredProcessingRunWithoutInputSnapshot_IsReclaimedAndCompleted()
    {
        var graph = await CreateGraphAsync(1, "analysis-legacy-processing");
        await DrainEligibleRunsAsync();
        var (run, _) = CreateRun(graph);
        var nlpClient = new FakeAnalysisWorkerNlpClient();

        using var scope = _factory.Services.CreateScope();
        var runs = scope.ServiceProvider.GetRequiredService<IAnalysisRunRepository>();
        var results = scope.ServiceProvider.GetRequiredService<IAnalysisDocumentResultRepository>();
        var documents = scope.ServiceProvider.GetRequiredService<IDatasetDocumentRepository>();
        var versions = scope.ServiceProvider.GetRequiredService<IDatasetVersionRepository>();
        await runs.AddAsync(run, Array.Empty<AnalysisRunInputDocument>());
        var claimed = await runs.TryClaimNextAsync("legacy-dead-worker", TimeSpan.FromSeconds(30));
        Assert.NotNull(claimed);
        await ExpireLeaseAsync(run.Id);

        var processor = CreateProcessor(runs, results, documents, versions, nlpClient, "legacy-recovery");
        Assert.True(await processor.ProcessNextAsync(CancellationToken.None));

        var completed = await runs.GetByIdAsync(graph.VersionId, run.Id);
        Assert.NotNull(completed);
        Assert.Equal(AnalysisStatus.Completed, completed.Status);
        Assert.Equal(2, completed.AttemptCount);
        Assert.Equal(2, completed.LeaseGeneration);
        Assert.Single(await runs.GetInputDocumentsAsync(run.Id));
        Assert.Single((await results.ListAsync(run.Id, 1, 10)).Items);
    }

    [Fact]
    public async Task ProcessNext_LegacyProcessingRunWithoutSnapshotOrLease_IsReclaimedAndCompleted()
    {
        var graph = await CreateGraphAsync(1, "analysis-legacy-null-lease");
        await DrainEligibleRunsAsync();
        var (run, _) = CreateRun(graph);
        var nlpClient = new FakeAnalysisWorkerNlpClient();

        using var scope = _factory.Services.CreateScope();
        var runs = scope.ServiceProvider.GetRequiredService<IAnalysisRunRepository>();
        var results = scope.ServiceProvider.GetRequiredService<IAnalysisDocumentResultRepository>();
        var documents = scope.ServiceProvider.GetRequiredService<IDatasetDocumentRepository>();
        var versions = scope.ServiceProvider.GetRequiredService<IDatasetVersionRepository>();
        await runs.AddAsync(run, Array.Empty<AnalysisRunInputDocument>());
        await ExecuteSqlAsync($"""
            UPDATE analysis_runs
            SET "Status" = 'Processing', "LockedBy" = 'legacy-dead-worker',
                "LockedUntilUtc" = NULL, "StartedAtUtc" = clock_timestamp()
            WHERE "Id" = {run.Id}
            """);

        var processor = CreateProcessor(runs, results, documents, versions, nlpClient, "legacy-recovery");
        Assert.True(await processor.ProcessNextAsync(CancellationToken.None));

        var completed = await runs.GetByIdAsync(graph.VersionId, run.Id);
        Assert.NotNull(completed);
        Assert.Equal(AnalysisStatus.Completed, completed.Status);
        Assert.Equal(1, completed.AttemptCount);
        Assert.Equal(1, completed.LeaseGeneration);
        Assert.Single(await runs.GetInputDocumentsAsync(run.Id));
        Assert.Single((await results.ListAsync(run.Id, 1, 10)).Items);
    }

    [Fact]
    public async Task ProcessNext_UnreconstructableLegacySnapshot_FailsWithDedicatedCode()
    {
        var graph = await CreateGraphAsync(1, "analysis-legacy-invalid");
        await DrainEligibleRunsAsync();
        var (run, _) = CreateRun(graph, inputCount: 2);
        var nlpClient = new FakeAnalysisWorkerNlpClient();

        using var scope = _factory.Services.CreateScope();
        var runs = scope.ServiceProvider.GetRequiredService<IAnalysisRunRepository>();
        var results = scope.ServiceProvider.GetRequiredService<IAnalysisDocumentResultRepository>();
        var documents = scope.ServiceProvider.GetRequiredService<IDatasetDocumentRepository>();
        var versions = scope.ServiceProvider.GetRequiredService<IDatasetVersionRepository>();
        await runs.AddAsync(run, Array.Empty<AnalysisRunInputDocument>());

        var processor = CreateProcessor(runs, results, documents, versions, nlpClient, "legacy-worker");
        Assert.True(await processor.ProcessNextAsync(CancellationToken.None));

        var failed = await runs.GetByIdAsync(graph.VersionId, run.Id);
        Assert.NotNull(failed);
        Assert.Equal(AnalysisStatus.Failed, failed.Status);
        Assert.Equal(AnalysisFailureCodes.LegacySnapshotUnavailable, failed.ErrorCode);
        Assert.NotEqual(AnalysisFailureCodes.InputChanged, failed.ErrorCode);
        Assert.Equal(0, nlpClient.ProcessCallCount);
        Assert.Equal(0, (await results.ListAsync(run.Id, 1, 10)).TotalCount);
    }

    [Fact]
    public async Task LegacyCompletedAndFailedRunsWithoutInputSnapshot_RemainQueryableAndAreNotClaimed()
    {
        var graph = await CreateGraphAsync(2, "analysis-legacy-terminal");
        await DrainEligibleRunsAsync();
        var (failedRun, _) = CreateRun(graph);
        var (completedRun, _) = CreateRun(graph, options: new PersianNlpOptions { DigitPolicy = "latin" });

        using (var scope = _factory.Services.CreateScope())
        {
            var runs = scope.ServiceProvider.GetRequiredService<IAnalysisRunRepository>();
            var results = scope.ServiceProvider.GetRequiredService<IAnalysisDocumentResultRepository>();
            var dbContext = scope.ServiceProvider.GetRequiredService<ZabanLabDbContext>();
            await runs.AddAsync(failedRun, Array.Empty<AnalysisRunInputDocument>());
            await runs.AddAsync(completedRun, Array.Empty<AnalysisRunInputDocument>());

            await ExecuteSqlAsync($"""
                UPDATE analysis_runs
                SET "Status" = 'Failed', "ErrorCode" = 'analysis.external_service_failed',
                    "ErrorMessage" = 'The legacy run failed.', "FailedAtUtc" = clock_timestamp()
                WHERE "Id" = {failedRun.Id}
                """);
            await ExecuteSqlAsync($"""
                UPDATE analysis_runs
                SET "Status" = 'Completed', "CompletedAtUtc" = clock_timestamp(),
                    "OutputSummary" = jsonb_build_object(),
                    "SummarySchemaVersion" = '1.0.0',
                    "PipelineVersion" = 'persian_standard-1.0.0',
                    "ServiceVersion" = '0.1.0'
                WHERE "Id" = {completedRun.Id}
                """);

            dbContext.AnalysisDocumentResults.Add(
                CompletedResult(failedRun.Id, graph.Documents[0], 1, Metrics()));
            await dbContext.SaveChangesAsync();

            var list = await runs.ListByVersionAsync(graph.VersionId, 1, 10);
            Assert.Equal(2, list.TotalCount);
            Assert.Contains(list.Items, item => item.Id == failedRun.Id && item.Status == "Failed");
            Assert.Contains(list.Items, item => item.Id == completedRun.Id && item.Status == "Completed");

            var storedFailed = await runs.GetByIdAsync(graph.VersionId, failedRun.Id);
            var storedCompleted = await runs.GetByIdAsync(graph.VersionId, completedRun.Id);
            Assert.NotNull(storedFailed);
            Assert.NotNull(storedCompleted);
            Assert.Equal(AnalysisStatus.Failed, storedFailed.Status);
            Assert.Equal(AnalysisStatus.Completed, storedCompleted.Status);
            Assert.Equal(1, (await results.ListAsync(failedRun.Id, 1, 10)).TotalCount);

            Assert.Null(await runs.TryClaimNextAsync("terminal-worker", TimeSpan.FromSeconds(30)));
        }
    }

    [Fact]
    public async Task MigrationPrecondition_RejectsDuplicateDocumentOrderWithoutDeletingRows()
    {
        var graph = await CreateGraphAsync(2, "analysis-migration-precheck");
        await DrainEligibleRunsAsync();
        var (run, inputs) = CreateRun(graph);

        using var scope = _factory.Services.CreateScope();
        var runs = scope.ServiceProvider.GetRequiredService<IAnalysisRunRepository>();
        var dbContext = scope.ServiceProvider.GetRequiredService<ZabanLabDbContext>();
        await runs.AddAsync(run, inputs);
        var claimed = await runs.TryClaimNextAsync("worker-1", TimeSpan.FromSeconds(30));
        Assert.NotNull(claimed);
        Assert.True(await runs.RecordPipelineMetadataAsync(
            run.Id, "worker-1", claimed.LeaseGeneration, DefaultMetadata));
        Assert.Equal(new AnalysisRunProgress(1, 0), await runs.SaveDocumentResultAsync(
            run.Id,
            "worker-1",
            claimed.LeaseGeneration,
            CompletedResult(run.Id, graph.Documents[0], 1, Metrics()),
            TimeSpan.FromSeconds(30)));

        const string preconditionSql = """
            DO $$
            BEGIN
                IF EXISTS (
                    SELECT 1
                    FROM analysis_document_results
                    GROUP BY "AnalysisRunId", "DocumentOrder"
                    HAVING COUNT(*) > 1
                ) THEN
                    RAISE EXCEPTION 'Cannot create unique index IX_analysis_document_results_AnalysisRunId_DocumentOrder: duplicate (AnalysisRunId, DocumentOrder) rows exist in analysis_document_results. Resolve the duplicates manually before running this migration. No rows were deleted.';
                END IF;
            END $$;
            """;

        PostgresException? captured = null;
        var strategy = dbContext.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync();
            await dbContext.Database.ExecuteSqlRawAsync(
                "DROP INDEX \"IX_analysis_document_results_AnalysisRunId_DocumentOrder\";");
            dbContext.AnalysisDocumentResults.Add(
                CompletedResult(run.Id, graph.Documents[1], 1, Metrics()));
            await dbContext.SaveChangesAsync();

            try
            {
                await dbContext.Database.ExecuteSqlRawAsync(preconditionSql);
            }
            catch (PostgresException exception)
            {
                captured = exception;
            }

            await transaction.RollbackAsync();
            dbContext.ChangeTracker.Clear();
        });

        Assert.NotNull(captured);
        Assert.Equal(PostgresErrorCodes.RaiseException, captured!.SqlState);
        Assert.Contains("duplicate (AnalysisRunId, DocumentOrder)", captured.MessageText);
        Assert.Contains("No rows were deleted", captured.MessageText);
        Assert.True(await runs.FailAsync(
            run.Id, "worker-1", claimed.LeaseGeneration, "test.cleanup", "Test cleanup."));
    }

    private static AnalysisRunProcessor CreateProcessor(
        IAnalysisRunRepository runs,
        IAnalysisDocumentResultRepository results,
        IDatasetDocumentRepository documents,
        IDatasetVersionRepository versions,
        FakeAnalysisWorkerNlpClient nlpClient,
        string workerId) =>
        new(
            runs,
            results,
            documents,
            versions,
            nlpClient,
            Options.Create(new AnalysisWorkerOptions
            {
                Enabled = true,
                WorkerId = workerId,
                ChunkSize = 2,
                LeaseSeconds = 120
            }),
            NullLogger<AnalysisRunProcessor>.Instance);
}
