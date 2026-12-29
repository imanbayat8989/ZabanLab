using ZabanLab.Domain.Common;
using ZabanLab.Domain.Modules.TextAnalysis;

namespace ZabanLab.UnitTests.Domain;

public sealed class AnalysisRunTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid UserId = Guid.CreateVersion7();

    private static AnalysisRun CreateRun(int inputCount = 2)
    {
        return AnalysisRun.Create(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            1,
            1,
            AnalysisType.TextPreprocessing,
            "{\"contractVersion\":1}",
            new string('a', 64),
            inputCount,
            UserId);
    }

    private static AnalysisDocumentMetrics Metrics() => new(
        10, 9, 20, 10, 9, 20, 1, 1, 2, 2, 2, 2, 2.5,
        0, 0, 0, 0, 0, 0, 0, 0, 1, 0);

    private static void SetMetadata(AnalysisRun run, string workerId = "worker-1")
    {
        run.SetProcessingMetadata(
            workerId,
            "persian_standard-1.0.0",
            "0.1.0",
            "python-configuration-hash",
            "hazm",
            "0.12.1",
            "1");
    }

    [Fact]
    public void Create_ValidRun_IsPendingWithSnapshotAndZeroCounters()
    {
        var run = CreateRun(inputCount: 3);

        Assert.Equal(AnalysisStatus.Pending, run.Status);
        Assert.Equal(AnalysisType.TextPreprocessing, run.AnalysisType);
        Assert.Equal(3, run.InputCount);
        Assert.Equal(0, run.ProcessedCount);
        Assert.Equal(0, run.FailedCount);
        Assert.Equal(0, run.AttemptCount);
        Assert.Equal(UserId, run.RequestedByUserId);
        Assert.Equal(new string('a', 64), run.ConfigurationHash);
        Assert.Null(run.PipelineVersion);
        Assert.Null(run.LockedBy);
        Assert.Null(run.LockedUntilUtc);
        Assert.Null(run.StartedAtUtc);
        Assert.Null(run.CompletedAtUtc);
        Assert.Null(run.FailedAtUtc);
    }

    [Fact]
    public void Create_InvalidValues_AreRejected()
    {
        var valid = Guid.CreateVersion7();

        Assert.Throws<DomainValidationException>(() => AnalysisRun.Create(
            Guid.Empty, valid, valid, 1, 1, AnalysisType.TextPreprocessing, "{}", new string('a', 64), 1, UserId));
        Assert.Throws<DomainValidationException>(() => AnalysisRun.Create(
            valid, Guid.Empty, valid, 1, 1, AnalysisType.TextPreprocessing, "{}", new string('a', 64), 1, UserId));
        Assert.Throws<DomainValidationException>(() => AnalysisRun.Create(
            valid, valid, Guid.Empty, 1, 1, AnalysisType.TextPreprocessing, "{}", new string('a', 64), 1, UserId));
        Assert.Throws<DomainValidationException>(() => AnalysisRun.Create(
            valid, valid, valid, 0, 1, AnalysisType.TextPreprocessing, "{}", new string('a', 64), 1, UserId));
        Assert.Throws<DomainValidationException>(() => AnalysisRun.Create(
            valid, valid, valid, 1, 0, AnalysisType.TextPreprocessing, "{}", new string('a', 64), 1, UserId));
        Assert.Throws<DomainValidationException>(() => AnalysisRun.Create(
            valid, valid, valid, 1, 1, (AnalysisType)999, "{}", new string('a', 64), 1, UserId));
        Assert.Throws<DomainValidationException>(() => AnalysisRun.Create(
            valid, valid, valid, 1, 1, AnalysisType.TextPreprocessing, " ", new string('a', 64), 1, UserId));
        Assert.Throws<DomainValidationException>(() => AnalysisRun.Create(
            valid, valid, valid, 1, 1, AnalysisType.TextPreprocessing, "{}", "ABC", 1, UserId));
        Assert.Throws<DomainValidationException>(() => AnalysisRun.Create(
            valid, valid, valid, 1, 1, AnalysisType.TextPreprocessing, "{}", new string('A', 64), 1, UserId));
        Assert.Throws<DomainValidationException>(() => AnalysisRun.Create(
            valid, valid, valid, 1, 1, AnalysisType.TextPreprocessing, "{}", new string('a', 64), 0, UserId));
        Assert.Throws<DomainValidationException>(() => AnalysisRun.Create(
            valid, valid, valid, 1, 1, AnalysisType.TextPreprocessing, "{}", new string('a', 64), 1, Guid.Empty));
    }

    [Fact]
    public void StartProcessing_SetsLeaseCountersAndStartTime()
    {
        var run = CreateRun();

        run.StartProcessing("worker-1", Now, Now.AddMinutes(2));

        Assert.Equal(AnalysisStatus.Processing, run.Status);
        Assert.Equal("worker-1", run.LockedBy);
        Assert.Equal(Now.AddMinutes(2), run.LockedUntilUtc);
        Assert.Equal(Now, run.StartedAtUtc);
        Assert.Equal(1, run.AttemptCount);
    }

    [Fact]
    public void StartProcessing_FromNonPendingStates_IsRejected()
    {
        var processing = CreateRun();
        processing.StartProcessing("worker-1", Now, Now.AddMinutes(2));
        Assert.Throws<DomainException>(() => processing.StartProcessing("worker-2", Now, Now.AddMinutes(2)));

        var completed = CreateRun(1);
        completed.StartProcessing("worker-1", Now, Now.AddMinutes(2));
        completed.SetProcessingMetadata(
            "worker-1", "pipeline-1", "service-1", "python-hash", "hazm", "1", "1");
        completed.UpdateProgress("worker-1", 1, 0);
        completed.Complete("worker-1", "pipeline-1", "service-1", "{}", "1.0.0", Now);
        Assert.Throws<DomainException>(() => completed.StartProcessing("worker-2", Now, Now.AddMinutes(2)));

        var failed = CreateRun(1);
        failed.StartProcessing("worker-1", Now, Now.AddMinutes(2));
        failed.Fail("worker-1", "code", "message", Now);
        Assert.Throws<DomainException>(() => failed.StartProcessing("worker-2", Now, Now.AddMinutes(2)));
    }

    [Fact]
    public void ReclaimExpiredLease_RequiresExpiredProcessingLease()
    {
        var run = CreateRun();
        run.StartProcessing("worker-1", Now, Now.AddMinutes(2));

        Assert.Throws<DomainException>(() => run.ReclaimExpiredLease(
            "worker-2", Now.AddMinutes(1), Now.AddMinutes(3)));

        var leaseUntil = Now.AddMinutes(2);
        run.ReclaimExpiredLease("worker-2", leaseUntil, leaseUntil.AddMinutes(2));

        Assert.Equal("worker-2", run.LockedBy);
        Assert.Equal(leaseUntil.AddMinutes(2), run.LockedUntilUtc);
        Assert.Equal(2, run.AttemptCount);
        Assert.Equal(Now, run.StartedAtUtc);

        var completed = CreateRun(1);
        completed.StartProcessing("worker-1", Now, Now.AddMinutes(2));
        completed.SetProcessingMetadata(
            "worker-1", "pipeline-1", "service-1", "python-hash", "hazm", "1", "1");
        completed.UpdateProgress("worker-1", 1, 0);
        completed.Complete("worker-1", "pipeline-1", "service-1", "{}", "1.0.0", Now);
        Assert.Throws<DomainException>(() => completed.ReclaimExpiredLease(
            "worker-2", Now.AddMinutes(3), Now.AddMinutes(4)));
    }

    [Fact]
    public void RenewLease_RequiresCurrentOwnerAndUnexpiredLease()
    {
        var run = CreateRun();
        run.StartProcessing("worker-1", Now, Now.AddMinutes(2));

        Assert.Throws<DomainException>(() => run.RenewLease("worker-2", Now, Now.AddMinutes(3)));
        Assert.Throws<DomainException>(() => run.RenewLease("worker-1", Now.AddMinutes(2), Now.AddMinutes(4)));

        run.RenewLease("worker-1", Now.AddMinutes(1), Now.AddMinutes(3));
        Assert.Equal(Now.AddMinutes(3), run.LockedUntilUtc);
    }

    [Fact]
    public void UpdateProgress_ValidatesBoundsAndOwnership_AndAllowsTransitions()
    {
        var run = CreateRun(3);
        run.StartProcessing("worker-1", Now, Now.AddMinutes(2));

        Assert.Throws<DomainException>(() => run.UpdateProgress("worker-2", 1, 0));
        Assert.Throws<DomainValidationException>(() => run.UpdateProgress("worker-1", -1, 0));
        Assert.Throws<DomainValidationException>(() => run.UpdateProgress("worker-1", 4, 0));
        Assert.Throws<DomainValidationException>(() => run.UpdateProgress("worker-1", 2, 2));

        run.UpdateProgress("worker-1", 2, 0);
        Assert.Equal(2, run.ProcessedCount);
        run.UpdateProgress("worker-1", 2, 0);
        run.UpdateProgress("worker-1", 1, 1);
        Assert.Equal(1, run.ProcessedCount);
        Assert.Equal(1, run.FailedCount);
    }

    [Fact]
    public void SetProcessingMetadata_IsCompleteAndStable()
    {
        var run = CreateRun();
        run.StartProcessing("worker-1", Now, Now.AddMinutes(2));

        SetMetadata(run);
        SetMetadata(run);

        Assert.Equal("persian_standard-1.0.0", run.PipelineVersion);
        Assert.Equal("0.1.0", run.ServiceVersion);
        Assert.Equal("python-configuration-hash", run.PythonConfigurationHash);
        Assert.Equal("hazm", run.TokenizerImplementation);
        Assert.Equal("0.12.1", run.TokenizerVersion);
        Assert.Equal("1", run.TokenizerAdapterVersion);
        Assert.True(run.HasCompleteProcessingMetadata);
        Assert.Throws<DomainException>(() =>
            run.SetProcessingMetadata("worker-1", "persian_standard-2.0.0", "0.1.0", "python-configuration-hash", "hazm", "0.12.1", "1"));
        Assert.Throws<DomainException>(() =>
            run.SetProcessingMetadata("worker-1", "persian_standard-1.0.0", "0.2.0", "python-configuration-hash", "hazm", "0.12.1", "1"));
        Assert.Throws<DomainException>(() =>
            run.SetProcessingMetadata("worker-1", "persian_standard-1.0.0", "0.1.0", "other-hash", "hazm", "0.12.1", "1"));
        Assert.Throws<DomainException>(() =>
            run.SetProcessingMetadata("worker-2", "persian_standard-1.0.0", "0.1.0", "python-configuration-hash", "hazm", "0.12.1", "1"));
        Assert.Throws<DomainValidationException>(() =>
            run.SetProcessingMetadata("worker-1", "", "0.1.0", "python-configuration-hash", "hazm", "0.12.1", "1"));
    }

    [Fact]
    public void SetProcessingMetadata_RequiresAllMetadataTogether()
    {
        var run = CreateRun();
        run.StartProcessing("worker-1", Now, Now.AddMinutes(2));

        Assert.Throws<DomainValidationException>(() =>
            run.SetProcessingMetadata("worker-1", "pipeline", "service", "", "hazm", "1", "1"));
        Assert.False(run.HasAnyProcessingMetadata);
    }

    [Fact]
    public void Complete_RequiresAllDocumentsAndNoFailures_AndIsTerminal()
    {
        var incomplete = CreateRun(2);
        incomplete.StartProcessing("worker-1", Now, Now.AddMinutes(2));
        incomplete.SetProcessingMetadata(
            "worker-1", "pipeline-1", "service-1", "python-hash", "hazm", "1", "1");
        incomplete.UpdateProgress("worker-1", 1, 0);
        Assert.Throws<DomainException>(() => incomplete.Complete(
            "worker-1", "pipeline-1", "service-1", "{}", "1.0.0", Now));

        var withFailure = CreateRun(2);
        withFailure.StartProcessing("worker-1", Now, Now.AddMinutes(2));
        withFailure.SetProcessingMetadata(
            "worker-1", "pipeline-1", "service-1", "python-hash", "hazm", "1", "1");
        withFailure.UpdateProgress("worker-1", 1, 1);
        Assert.Throws<DomainException>(() => withFailure.Complete(
            "worker-1", "pipeline-1", "service-1", "{}", "1.0.0", Now));

        var withoutMetadata = CreateRun(2);
        withoutMetadata.StartProcessing("worker-1", Now, Now.AddMinutes(2));
        withoutMetadata.UpdateProgress("worker-1", 2, 0);
        Assert.Throws<DomainException>(() => withoutMetadata.Complete(
            "worker-1", "pipeline-1", "service-1", "{}", "1.0.0", Now));

        var run = CreateRun(2);
        run.StartProcessing("worker-1", Now, Now.AddMinutes(2));
        run.SetProcessingMetadata(
            "worker-1", "pipeline-1", "service-1", "python-hash", "hazm", "1", "1");
        run.UpdateProgress("worker-1", 2, 0);
        run.Complete("worker-1", "pipeline-1", "service-1", "{\"ok\":true}", "1.0.0", Now.AddMinutes(1));

        Assert.Equal(AnalysisStatus.Completed, run.Status);
        Assert.Equal(Now.AddMinutes(1), run.CompletedAtUtc);
        Assert.Null(run.LockedBy);
        Assert.Null(run.LockedUntilUtc);
        Assert.Equal("{\"ok\":true}", run.OutputSummary);
        Assert.Equal("1.0.0", run.SummarySchemaVersion);
        Assert.Equal("pipeline-1", run.PipelineVersion);

        Assert.Throws<DomainException>(() =>
            run.Fail("worker-1", "code", "message", Now.AddMinutes(2)));
        Assert.Throws<DomainException>(() => run.ReleaseLease("worker-1"));
        Assert.Throws<DomainException>(() =>
            run.Complete("worker-1", "pipeline-1", "service-1", "{}", "1.0.0", Now.AddMinutes(2)));
    }

    [Fact]
    public void Fail_SetsSafeErrorAndIsTerminal_AndCannotComplete()
    {
        var run = CreateRun();
        run.StartProcessing("worker-1", Now, Now.AddMinutes(2));
        run.UpdateProgress("worker-1", 1, 0);

        run.Fail("worker-1", "analysis.external_service_failed", "The AI service is unavailable.", Now.AddSeconds(5));

        Assert.Equal(AnalysisStatus.Failed, run.Status);
        Assert.Equal("analysis.external_service_failed", run.ErrorCode);
        Assert.Equal("The AI service is unavailable.", run.ErrorMessage);
        Assert.Equal(Now.AddSeconds(5), run.FailedAtUtc);
        Assert.Null(run.LockedBy);
        Assert.Null(run.CompletedAtUtc);

        Assert.Throws<DomainException>(() =>
            run.Complete("worker-1", "pipeline-1", "service-1", "{}", "1.0.0", Now.AddMinutes(2)));
        Assert.Throws<DomainException>(() => run.StartProcessing("worker-1", Now.AddMinutes(3), Now.AddMinutes(4)));
    }

    [Fact]
    public void ReleaseLease_ReturnsRunToPendingForGracefulRecovery()
    {
        var run = CreateRun();
        run.StartProcessing("worker-1", Now, Now.AddMinutes(2));
        run.UpdateProgress("worker-1", 1, 0);

        Assert.Throws<DomainException>(() => run.ReleaseLease("worker-2"));

        run.ReleaseLease("worker-1");

        Assert.Equal(AnalysisStatus.Pending, run.Status);
        Assert.Null(run.LockedBy);
        Assert.Null(run.LockedUntilUtc);
        Assert.Null(run.StartedAtUtc);
        Assert.Equal(1, run.ProcessedCount);
        Assert.Equal(1, run.AttemptCount);
    }

    [Fact]
    public void DocumentResult_CompletedAndFailedSnapshotsStayImmutable()
    {
        var runId = Guid.CreateVersion7();
        var documentId = Guid.CreateVersion7();
        var hash = new string('b', 64);
        var completed = AnalysisDocumentResult.CreateCompleted(
            runId, documentId, " ext-1 ", hash, 1, Metrics());

        Assert.Equal(AnalysisDocumentStatus.Completed, completed.Status);
        Assert.Equal("ext-1", completed.ExternalId);
        Assert.Equal(hash, completed.TextHash);
        Assert.Equal(2, completed.TokenCount);
        Assert.Null(completed.ErrorCode);

        var failed = AnalysisDocumentResult.CreateFailed(
            runId, documentId, null, hash, 2, "analysis.document_processing_failed", "The document could not be analyzed.");

        Assert.Equal(AnalysisDocumentStatus.Failed, failed.Status);
        Assert.Equal(0, failed.TokenCount);
        Assert.Equal("analysis.document_processing_failed", failed.ErrorCode);

        completed.ApplyFailed("analysis.contract_mismatch", "Mismatch.");
        Assert.Equal(AnalysisDocumentStatus.Failed, completed.Status);
        Assert.Equal(0, completed.TokenCount);
        Assert.Equal("analysis.contract_mismatch", completed.ErrorCode);

        completed.ApplyFrom(AnalysisDocumentResult.CreateCompleted(
            runId, documentId, null, hash, 1, Metrics()));
        Assert.Equal(AnalysisDocumentStatus.Completed, completed.Status);
        Assert.Equal(2, completed.TokenCount);
        Assert.Null(completed.ErrorCode);

        completed.ApplyFailed("analysis.document_processing_failed", "The document could not be analyzed.");
        Assert.Equal(AnalysisDocumentStatus.Failed, completed.Status);
        completed.ApplyFrom(AnalysisDocumentResult.CreateCompleted(
            runId, documentId, null, hash, 1, Metrics()));
        Assert.Equal(AnalysisDocumentStatus.Completed, completed.Status);

        var otherHash = AnalysisDocumentResult.CreateCompleted(
            runId, documentId, null, new string('c', 64), 1, Metrics());
        Assert.Throws<DomainException>(() => completed.ApplyFrom(otherHash));
        Assert.Equal(hash, completed.TextHash);
    }

    [Fact]
    public void DocumentResult_InvalidValues_AreRejected()
    {
        var runId = Guid.CreateVersion7();
        var documentId = Guid.CreateVersion7();
        var hash = new string('b', 64);

        Assert.Throws<DomainValidationException>(() => AnalysisDocumentResult.CreateCompleted(
            Guid.Empty, documentId, null, hash, 1, Metrics()));
        Assert.Throws<DomainValidationException>(() => AnalysisDocumentResult.CreateCompleted(
            runId, Guid.Empty, null, hash, 1, Metrics()));
        Assert.Throws<DomainValidationException>(() => AnalysisDocumentResult.CreateCompleted(
            runId, documentId, null, "short", 1, Metrics()));
        Assert.Throws<DomainValidationException>(() => AnalysisDocumentResult.CreateCompleted(
            runId, documentId, null, hash, 0, Metrics()));
        Assert.Throws<DomainValidationException>(() => AnalysisDocumentResult.CreateCompleted(
            runId, documentId, null, hash, 1, Metrics() with { TokenCount = -1 }));
        Assert.Throws<DomainValidationException>(() => AnalysisDocumentResult.CreateCompleted(
            runId, documentId, null, hash, 1, Metrics() with { WordTokenCount = 3 }));
        Assert.Throws<DomainValidationException>(() => AnalysisDocumentResult.CreateCompleted(
            runId, documentId, null, hash, 1, Metrics() with { UniqueWordCount = 3 }));
        Assert.Throws<DomainValidationException>(() => AnalysisDocumentResult.CreateCompleted(
            runId, documentId, null, hash, 1, Metrics() with { PunctuationTokenCount = 1 }));
        Assert.Throws<DomainValidationException>(() => AnalysisDocumentResult.CreateCompleted(
            runId, documentId, null, hash, 1, Metrics() with { RawCharacterCountWithoutWhitespace = 11 }));
        Assert.Throws<DomainValidationException>(() => AnalysisDocumentResult.CreateCompleted(
            runId, documentId, null, hash, 1, Metrics() with { DigitCount = 11 }));
        Assert.Throws<DomainValidationException>(() => AnalysisDocumentResult.CreateFailed(
            runId, documentId, null, hash, 1, " ", "message"));
        Assert.Throws<DomainValidationException>(() => AnalysisDocumentResult.CreateFailed(
            runId, documentId, null, hash, 1, "code", " "));
    }
}
