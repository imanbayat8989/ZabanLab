using Microsoft.EntityFrameworkCore;
using Npgsql;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Modules.TextAnalysis.Contracts;
using ZabanLab.Domain.Common;
using ZabanLab.Domain.Modules.Datasets;
using ZabanLab.Domain.Modules.TextAnalysis;

namespace ZabanLab.Infrastructure.Persistence.Repositories;

/// <summary>
/// EF Core implementation of analysis run persistence and the PostgreSQL lease queue.
/// Every worker operation uses a short transaction, locks the analysis_runs row first
/// and validates the active lease against PostgreSQL time. No transaction stays open
/// during HTTP calls.
/// </summary>
public sealed class AnalysisRunRepository : IAnalysisRunRepository
{
    private const string ActiveConflictMessage =
        "An active analysis run already exists for this dataset version and configuration.";

    private const string ActiveConstraintName =
        "IX_analysis_runs_ActiveVersionConfiguration";

    private readonly ZabanLabDbContext _dbContext;

    public AnalysisRunRepository(ZabanLabDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task AddAsync(
        AnalysisRun run,
        IReadOnlyList<AnalysisRunInputDocument> inputs,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(inputs);

        _dbContext.AnalysisRuns.Add(run);
        _dbContext.AnalysisRunInputs.AddRange(inputs);

        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsActiveConflict(exception))
        {
            _dbContext.ChangeTracker.Clear();
            throw new ConflictException(ActiveConflictMessage);
        }
    }

    public Task<AnalysisRun?> GetByIdAsync(
        Guid datasetVersionId,
        Guid runId,
        CancellationToken cancellationToken = default) =>
        _dbContext.AnalysisRuns
            .AsNoTracking()
            .FirstOrDefaultAsync(
                run => run.DatasetVersionId == datasetVersionId && run.Id == runId,
                cancellationToken);

    public async Task<IReadOnlyList<AnalysisRunInputDocument>> GetInputDocumentsAsync(
        Guid runId,
        CancellationToken cancellationToken = default) =>
        await _dbContext.AnalysisRunInputs
            .AsNoTracking()
            .Where(input => input.AnalysisRunId == runId)
            .OrderBy(input => input.DocumentOrder)
            .ToListAsync(cancellationToken);

    public Task<bool> HasActiveRunAsync(
        Guid datasetVersionId,
        AnalysisType analysisType,
        string configurationHash,
        CancellationToken cancellationToken = default) =>
        _dbContext.AnalysisRuns.AnyAsync(
            run =>
                run.DatasetVersionId == datasetVersionId &&
                run.AnalysisType == analysisType &&
                run.ConfigurationHash == configurationHash &&
                (run.Status == AnalysisStatus.Pending || run.Status == AnalysisStatus.Processing),
            cancellationToken);

    public async Task<(IReadOnlyList<AnalysisRunSummaryDto> Items, int TotalCount)> ListByVersionAsync(
        Guid datasetVersionId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var query = _dbContext.AnalysisRuns
            .AsNoTracking()
            .Where(run => run.DatasetVersionId == datasetVersionId);

        var totalCount = await query.CountAsync(cancellationToken);

        var rows = await query
            .OrderByDescending(run => run.CreatedAtUtc)
            .ThenByDescending(run => run.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(run => new
            {
                run.Id,
                run.ProjectId,
                run.DatasetId,
                run.DatasetVersionId,
                run.DatasetVersionNumber,
                run.ContentRevision,
                run.AnalysisType,
                run.PipelineVersion,
                run.ServiceVersion,
                run.ConfigurationHash,
                run.Status,
                run.InputCount,
                run.ProcessedCount,
                run.FailedCount,
                run.ErrorCode,
                run.ErrorMessage,
                run.RequestedByUserId,
                run.CreatedAtUtc,
                run.StartedAtUtc,
                run.CompletedAtUtc,
                run.FailedAtUtc
            })
            .ToListAsync(cancellationToken);

        var items = rows
            .Select(run => new AnalysisRunSummaryDto(
                run.Id,
                run.ProjectId,
                run.DatasetId,
                run.DatasetVersionId,
                run.DatasetVersionNumber,
                run.ContentRevision,
                run.AnalysisType.ToString(),
                run.PipelineVersion,
                run.ServiceVersion,
                run.ConfigurationHash,
                run.Status.ToString(),
                run.InputCount,
                run.ProcessedCount,
                run.FailedCount,
                run.ErrorCode,
                run.ErrorMessage,
                run.RequestedByUserId,
                run.CreatedAtUtc,
                run.StartedAtUtc,
                run.CompletedAtUtc,
                run.FailedAtUtc))
            .ToList();

        return (items, totalCount);
    }

    public Task<AnalysisRun?> TryClaimNextAsync(
        string workerId,
        TimeSpan leaseDuration,
        CancellationToken cancellationToken = default)
    {
        var strategy = _dbContext.Database.CreateExecutionStrategy();

        return strategy.ExecuteAsync(async () =>
        {
            _dbContext.ChangeTracker.Clear();

            await using var transaction = await _dbContext.Database
                .BeginTransactionAsync(cancellationToken);

            var nowUtc = await GetDatabaseNowAsync(cancellationToken);

            var candidateIds = await _dbContext.Database
                .SqlQuery<Guid>($"""
                    SELECT "Id" AS "Value"
                    FROM analysis_runs
                    WHERE "Status" = 'Pending'
                       OR ("Status" = 'Processing'
                           AND ("LockedUntilUtc" IS NULL OR "LockedUntilUtc" <= {nowUtc}))
                    ORDER BY "CreatedAtUtc", "Id"
                    LIMIT 1
                    FOR UPDATE SKIP LOCKED
                    """)
                .ToListAsync(cancellationToken);

            if (candidateIds.Count == 0)
            {
                await transaction.RollbackAsync(cancellationToken);
                return null;
            }

            var candidateId = candidateIds[0];
            var run = await _dbContext.AnalysisRuns.FirstAsync(
                candidate => candidate.Id == candidateId,
                cancellationToken);

            var leaseUntilUtc = nowUtc.Add(leaseDuration);

            if (run.Status == AnalysisStatus.Pending)
            {
                run.StartProcessing(workerId, nowUtc, leaseUntilUtc);
            }
            else
            {
                run.ReclaimExpiredLease(workerId, nowUtc, leaseUntilUtc);
            }

            await _dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return run;
        });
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

        var strategy = _dbContext.Database.CreateExecutionStrategy();

        return strategy.ExecuteAsync(async () =>
        {
            _dbContext.ChangeTracker.Clear();

            await using var transaction = await _dbContext.Database
                .BeginTransactionAsync(cancellationToken);

            var nowUtc = await GetDatabaseNowAsync(cancellationToken);
            var normalizedWorker = NormalizeWorker(workerId);
            var run = await LockActiveLeaseAsync(
                runId,
                normalizedWorker,
                leaseToken,
                nowUtc,
                cancellationToken);

            if (run is null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return (AnalysisRunProgress?)null;
            }

            var expectedInput = await _dbContext.AnalysisRunInputs
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    input => input.AnalysisRunId == runId &&
                             input.DatasetDocumentId == result.DatasetDocumentId,
                    cancellationToken);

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

            var conflictingOrder = await _dbContext.AnalysisDocumentResults
                .AnyAsync(
                    candidate =>
                        candidate.AnalysisRunId == runId &&
                        candidate.DocumentOrder == result.DocumentOrder &&
                        candidate.DatasetDocumentId != result.DatasetDocumentId,
                    cancellationToken);

            if (conflictingOrder)
            {
                throw new AnalysisResultIntegrityException(
                    "The document result order conflicts with another stored result.");
            }

            var existing = await _dbContext.AnalysisDocumentResults.FirstOrDefaultAsync(
                candidate =>
                    candidate.AnalysisRunId == runId &&
                    candidate.DatasetDocumentId == result.DatasetDocumentId,
                cancellationToken);

            if (existing is null)
            {
                _dbContext.AnalysisDocumentResults.Add(result);
            }
            else
            {
                if (existing.DocumentOrder != result.DocumentOrder)
                {
                    throw new AnalysisResultIntegrityException(
                        "The stored document result order cannot change.");
                }

                if (!string.Equals(existing.TextHash, result.TextHash, StringComparison.Ordinal))
                {
                    throw new AnalysisIntegrityException(
                        "The stored document result does not match the published document hash.");
                }

                existing.ApplyFrom(result);
            }

            try
            {
                await _dbContext.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (IsUniqueViolation(exception))
            {
                throw new AnalysisResultIntegrityException(
                    "The document result conflicts with another stored result.");
            }

            var completedCount = await _dbContext.AnalysisDocumentResults.CountAsync(
                candidate =>
                    candidate.AnalysisRunId == runId &&
                    candidate.Status == AnalysisDocumentStatus.Completed,
                cancellationToken);
            var failedCount = await _dbContext.AnalysisDocumentResults.CountAsync(
                candidate =>
                    candidate.AnalysisRunId == runId &&
                    candidate.Status == AnalysisDocumentStatus.Failed,
                cancellationToken);

            if (completedCount + failedCount > run.InputCount)
            {
                throw new AnalysisResultIntegrityException(
                    "The persisted result count exceeds the analysis input count.");
            }

            run.UpdateProgress(normalizedWorker, completedCount, failedCount);
            run.RenewLease(normalizedWorker, nowUtc, nowUtc.Add(leaseDuration));

            await _dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return (AnalysisRunProgress?)new AnalysisRunProgress(completedCount, failedCount);
        });
    }

    public Task<bool> BackfillInputSnapshotAsync(
        Guid runId,
        string workerId,
        long leaseToken,
        IReadOnlyList<AnalysisRunInputDocument> inputs,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(inputs);

        var strategy = _dbContext.Database.CreateExecutionStrategy();

        return strategy.ExecuteAsync(async () =>
        {
            _dbContext.ChangeTracker.Clear();

            await using var transaction = await _dbContext.Database
                .BeginTransactionAsync(cancellationToken);

            var nowUtc = await GetDatabaseNowAsync(cancellationToken);
            var normalizedWorker = NormalizeWorker(workerId);
            var run = await LockActiveLeaseAsync(
                runId,
                normalizedWorker,
                leaseToken,
                nowUtc,
                cancellationToken);

            if (run is null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return false;
            }

            var existing = await _dbContext.AnalysisRunInputs
                .AsNoTracking()
                .Where(input => input.AnalysisRunId == runId)
                .OrderBy(input => input.DocumentOrder)
                .ToListAsync(cancellationToken);

            if (existing.Count > 0)
            {
                EnsureSameSnapshot(existing, inputs);
                await transaction.RollbackAsync(cancellationToken);
                return true;
            }

            ValidateInputSnapshotRows(run, inputs);
            await ValidateCurrentDatasetInputAsync(run, inputs, cancellationToken);

            var storedIdentities = await _dbContext.AnalysisDocumentResults
                .AsNoTracking()
                .Where(result => result.AnalysisRunId == runId)
                .OrderBy(result => result.DocumentOrder)
                .Select(result => new { result.DatasetDocumentId, result.DocumentOrder, result.TextHash })
                .ToListAsync(cancellationToken);

            foreach (var stored in storedIdentities)
            {
                var orderIndex = stored.DocumentOrder - 1;

                if (orderIndex < 0 ||
                    orderIndex >= inputs.Count ||
                    inputs[orderIndex].DatasetDocumentId != stored.DatasetDocumentId ||
                    !string.Equals(inputs[orderIndex].TextHash, stored.TextHash, StringComparison.Ordinal))
                {
                    throw new AnalysisIntegrityException(
                        "A stored legacy result does not match the reconstructed input snapshot.");
                }
            }

            _dbContext.AnalysisRunInputs.AddRange(inputs);
            await _dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return true;
        });
    }

    public Task<bool> RecordPipelineMetadataAsync(
        Guid runId,
        string workerId,
        long leaseToken,
        AnalysisRunMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(metadata);

        var strategy = _dbContext.Database.CreateExecutionStrategy();

        return strategy.ExecuteAsync(async () =>
        {
            _dbContext.ChangeTracker.Clear();

            await using var transaction = await _dbContext.Database
                .BeginTransactionAsync(cancellationToken);

            var nowUtc = await GetDatabaseNowAsync(cancellationToken);
            var normalizedWorker = NormalizeWorker(workerId);
            var run = await LockActiveLeaseAsync(
                runId,
                normalizedWorker,
                leaseToken,
                nowUtc,
                cancellationToken);

            if (run is null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return false;
            }

            run.SetProcessingMetadata(
                normalizedWorker,
                metadata.PipelineVersion,
                metadata.ServiceVersion,
                metadata.PythonConfigurationHash,
                metadata.TokenizerImplementation,
                metadata.TokenizerVersion,
                metadata.TokenizerAdapterVersion);

            await _dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return true;
        });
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
        var strategy = _dbContext.Database.CreateExecutionStrategy();

        return strategy.ExecuteAsync(async () =>
        {
            _dbContext.ChangeTracker.Clear();

            await using var transaction = await _dbContext.Database
                .BeginTransactionAsync(cancellationToken);

            var nowUtc = await GetDatabaseNowAsync(cancellationToken);
            var normalizedWorker = NormalizeWorker(workerId);
            var run = await LockActiveLeaseAsync(
                runId,
                normalizedWorker,
                leaseToken,
                nowUtc,
                cancellationToken);

            if (run is null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return false;
            }

            var inputs = await _dbContext.AnalysisRunInputs
                .AsNoTracking()
                .Where(input => input.AnalysisRunId == runId)
                .OrderBy(input => input.DocumentOrder)
                .ToListAsync(cancellationToken);

            ValidateInputSnapshotRows(run, inputs);

            await ValidateCurrentDatasetInputAsync(run, inputs, cancellationToken);

            var results = await _dbContext.AnalysisDocumentResults
                .AsNoTracking()
                .Where(result => result.AnalysisRunId == runId)
                .OrderBy(result => result.DocumentOrder)
                .ToListAsync(cancellationToken);

            if (results.Count != run.InputCount || inputs.Count != run.InputCount)
            {
                throw new AnalysisResultIntegrityException(
                    "The analysis run does not have exactly one result per input document.");
            }

            for (var index = 0; index < inputs.Count; index++)
            {
                var input = inputs[index];
                var result = results[index];

                if (result.DocumentOrder != input.DocumentOrder ||
                    result.DatasetDocumentId != input.DatasetDocumentId ||
                    !string.Equals(result.TextHash, input.TextHash, StringComparison.Ordinal))
                {
                    throw new AnalysisResultIntegrityException(
                        "A document result does not match the analysis input snapshot.");
                }

                if (result.Status != AnalysisDocumentStatus.Completed)
                {
                    throw new AnalysisResultIntegrityException(
                        "A failed or incomplete document result prevents completion.");
                }
            }

            var completedCount = results.Count(result => result.Status == AnalysisDocumentStatus.Completed);
            var failedCount = results.Count(result => result.Status == AnalysisDocumentStatus.Failed);

            if (completedCount != run.InputCount || failedCount != 0)
            {
                throw new AnalysisResultIntegrityException(
                    "The analysis run is not complete.");
            }

            run.UpdateProgress(normalizedWorker, completedCount, failedCount);

            try
            {
                run.Complete(
                    normalizedWorker,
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

            await _dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return true;
        });
    }

    public Task<bool> FailAsync(
        Guid runId,
        string workerId,
        long leaseToken,
        string errorCode,
        string errorMessage,
        CancellationToken cancellationToken = default)
    {
        var strategy = _dbContext.Database.CreateExecutionStrategy();

        return strategy.ExecuteAsync(async () =>
        {
            _dbContext.ChangeTracker.Clear();

            await using var transaction = await _dbContext.Database
                .BeginTransactionAsync(cancellationToken);

            var nowUtc = await GetDatabaseNowAsync(cancellationToken);
            var normalizedWorker = NormalizeWorker(workerId);
            var run = await LockActiveLeaseAsync(
                runId,
                normalizedWorker,
                leaseToken,
                nowUtc,
                cancellationToken);

            if (run is null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return false;
            }

            run.Fail(normalizedWorker, errorCode, errorMessage, nowUtc);

            await _dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return true;
        });
    }

    public Task<bool> ReleaseLeaseAsync(
        Guid runId,
        string workerId,
        long leaseToken,
        CancellationToken cancellationToken = default)
    {
        var strategy = _dbContext.Database.CreateExecutionStrategy();

        return strategy.ExecuteAsync(async () =>
        {
            _dbContext.ChangeTracker.Clear();

            await using var transaction = await _dbContext.Database
                .BeginTransactionAsync(cancellationToken);

            var nowUtc = await GetDatabaseNowAsync(cancellationToken);
            var normalizedWorker = NormalizeWorker(workerId);
            var run = await LockActiveLeaseAsync(
                runId,
                normalizedWorker,
                leaseToken,
                nowUtc,
                cancellationToken);

            if (run is null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return false;
            }

            run.ReleaseLease(normalizedWorker);

            await _dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return true;
        });
    }

    private async Task<DateTimeOffset> GetDatabaseNowAsync(CancellationToken cancellationToken)
    {
        var values = await _dbContext.Database
            .SqlQuery<DateTime>($"SELECT clock_timestamp() AS \"Value\"")
            .ToListAsync(cancellationToken);

        return new DateTimeOffset(DateTime.SpecifyKind(values[0], DateTimeKind.Utc));
    }

    private async Task<AnalysisRun?> LockActiveLeaseAsync(
        Guid runId,
        string normalizedWorker,
        long leaseToken,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        if (normalizedWorker.Length == 0)
        {
            return null;
        }

        var lockedIds = await _dbContext.Database
            .SqlQuery<Guid>($"""
                SELECT "Id" AS "Value"
                FROM analysis_runs
                WHERE "Id" = {runId}
                  AND "Status" = 'Processing'
                  AND "LockedBy" = {normalizedWorker}
                  AND "LockedUntilUtc" IS NOT NULL
                  AND "LockedUntilUtc" > {nowUtc}
                  AND "LeaseGeneration" = {leaseToken}
                FOR UPDATE
                """)
            .ToListAsync(cancellationToken);

        if (lockedIds.Count == 0)
        {
            return null;
        }

        return await _dbContext.AnalysisRuns.FirstAsync(
            candidate => candidate.Id == runId,
            cancellationToken);
    }

    private static void EnsureSameSnapshot(
        IReadOnlyList<AnalysisRunInputDocument> existing,
        IReadOnlyList<AnalysisRunInputDocument> expected)
    {
        if (existing.Count != expected.Count)
        {
            throw new AnalysisIntegrityException(
                "The stored analysis input snapshot does not match the expected snapshot.");
        }

        for (var index = 0; index < existing.Count; index++)
        {
            var stored = existing[index];
            var candidate = expected[index];

            if (stored.AnalysisRunId != candidate.AnalysisRunId ||
                stored.DocumentOrder != candidate.DocumentOrder ||
                stored.DatasetDocumentId != candidate.DatasetDocumentId ||
                !string.Equals(stored.TextHash, candidate.TextHash, StringComparison.Ordinal))
            {
                throw new AnalysisIntegrityException(
                    "The stored analysis input snapshot does not match the expected snapshot.");
            }
        }
    }

    private static void ValidateInputSnapshotRows(
        AnalysisRun run,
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

            if (input.DocumentOrder != index + 1 ||
                input.AnalysisRunId != run.Id ||
                !documentIds.Add(input.DatasetDocumentId))
            {
                throw new AnalysisIntegrityException(
                    "The analysis input snapshot is not a contiguous ordered document list.");
            }
        }
    }

    private async Task ValidateCurrentDatasetInputAsync(
        AnalysisRun run,
        IReadOnlyList<AnalysisRunInputDocument> inputs,
        CancellationToken cancellationToken)
    {
        var version = await _dbContext.DatasetVersions
            .AsNoTracking()
            .FirstOrDefaultAsync(
                candidate => candidate.Id == run.DatasetVersionId,
                cancellationToken);

        if (version is null ||
            version.DatasetId != run.DatasetId ||
            version.VersionNumber != run.DatasetVersionNumber ||
            version.Status != DatasetVersionStatus.Published ||
            version.ContentRevision != run.ContentRevision)
        {
            throw new AnalysisIntegrityException(
                "The dataset version no longer matches the analysis input snapshot.");
        }

        var currentDocuments = await _dbContext.DatasetDocuments
            .AsNoTracking()
            .Where(document => document.DatasetVersionId == run.DatasetVersionId)
            .OrderBy(document => document.CreatedAtUtc)
            .ThenBy(document => document.Id)
            .Select(document => new { document.Id, document.TextHash })
            .ToListAsync(cancellationToken);

        if (currentDocuments.Count != inputs.Count)
        {
            throw new AnalysisIntegrityException(
                "The dataset version document count no longer matches the analysis input snapshot.");
        }

        for (var index = 0; index < inputs.Count; index++)
        {
            var input = inputs[index];
            var current = currentDocuments[index];

            if (current.Id != input.DatasetDocumentId ||
                !string.Equals(current.TextHash, input.TextHash, StringComparison.Ordinal))
            {
                throw new AnalysisIntegrityException(
                    "The dataset version content no longer matches the analysis input snapshot.");
            }
        }
    }

    private static string NormalizeWorker(string workerId) =>
        workerId?.Trim() ?? string.Empty;

    private static bool IsActiveConflict(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException
                {
                    SqlState: PostgresErrorCodes.UniqueViolation,
                    ConstraintName: ActiveConstraintName
                })
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsUniqueViolation(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                return true;
            }
        }

        return false;
    }
}
