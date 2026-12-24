using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Domain.Modules.Datasets;
using ZabanLab.Infrastructure.Persistence;
using ZabanLab.IntegrationTests.TestSupport;

namespace ZabanLab.IntegrationTests.Persistence;

[Collection(PostgresCollection.Name)]
public sealed class DatasetRepositoryIntegrationTests
{
    private readonly PostgresApiFactory _factory;

    public DatasetRepositoryIntegrationTests(PostgresApiFactory factory)
    {
        _factory = factory;
    }

    private async Task<(Guid OwnerId, Guid ProjectId, Dataset Dataset, DatasetVersion Version)> CreateGraphAsync(
        IServiceScope scope,
        string prefix)
    {
        var ownerId = await DatasetIntegrationTestData.CreateUserAsync(scope, prefix);
        var project = await DatasetIntegrationTestData.CreateProjectAsync(scope, ownerId);
        var (dataset, version) = await DatasetIntegrationTestData.CreateDatasetAsync(scope, project.Id);
        return (ownerId, project.Id, dataset, version);
    }

    [Fact]
    public async Task DatasetRepository_CrudListSearchPagingAndSoftDeleteFiltersWork()
    {
        Guid ownerId;
        Guid projectId;
        Guid datasetId;
        Guid secondId;

        using (var scope = _factory.Services.CreateScope())
        {
            ownerId = await DatasetIntegrationTestData.CreateUserAsync(scope, "dataset-crud");
            var project = await DatasetIntegrationTestData.CreateProjectAsync(scope, ownerId);
            projectId = project.Id;

            var datasets = scope.ServiceProvider.GetRequiredService<IDatasetRepository>();
            var versions = scope.ServiceProvider.GetRequiredService<IDatasetVersionRepository>();
            var documents = scope.ServiceProvider.GetRequiredService<IDatasetDocumentRepository>();
            var assets = scope.ServiceProvider.GetRequiredService<IDatasetAssetRepository>();

            var first = Dataset.Create(projectId, "Persian Corpus Alpha", "First searchable corpus", "fa");
            first.AllocateNextVersionNumber();
            var firstVersion = DatasetVersion.CreateDraft(first.Id, 1);
            await datasets.AddAsync(first);
            await versions.AddAsync(firstVersion);
            datasetId = first.Id;

            var second = Dataset.Create(projectId, "Beta Corpus", null, "fa");
            second.AllocateNextVersionNumber();
            var secondVersion = DatasetVersion.CreateDraft(second.Id, 1);
            await datasets.AddAsync(second);
            await versions.AddAsync(secondVersion);
            secondId = second.Id;

            Assert.True(await datasets.NameExistsAsync(projectId, " persian corpus alpha "));
            Assert.False(await datasets.NameExistsAsync(projectId, "Persian Corpus Alpha", excludeDatasetId: datasetId));
            Assert.False(await datasets.NameExistsAsync(projectId, "missing dataset"));

            var page = await datasets.ListAsync(
                new DatasetListFilter(projectId, 1, 1, null, "corpus", "name", false, false));
            Assert.Equal(2, page.TotalCount);
            Assert.Single(page.Items);
            Assert.Equal("Beta Corpus", page.Items[0].Name);

            var descriptionSearch = await datasets.ListAsync(
                new DatasetListFilter(projectId, 1, 20, null, "searchable", "name", false, false));
            Assert.Single(descriptionSearch.Items);
            Assert.Equal(datasetId, descriptionSearch.Items[0].Id);

            var activeOnly = await datasets.ListAsync(
                new DatasetListFilter(projectId, 1, 20, DatasetStatus.Active, null, "name", false, false));
            Assert.Equal(0, activeOnly.TotalCount);

            const string text = "سلام دنیا";
            await documents.AddRangeAsync(
            [
                DatasetDocument.Create(firstVersion.Id, text, "doc-1", "First document")
            ]);
            await assets.AddAsync(DatasetIntegrationTestData.CreateAsset(firstVersion.Id));

            var statistics = await versions.GetStatisticsAsync(firstVersion.Id);
            Assert.Equal(1, statistics.DocumentCount);
            Assert.Equal(1, statistics.AssetCount);
            Assert.Equal(text.Length, statistics.TotalCharacterCount);

            var numbers = await versions.GetVersionNumbersAsync(first.Id);
            Assert.Equal(1, numbers.DraftVersionNumber);
            Assert.Null(numbers.LatestPublishedVersionNumber);

            first.UpdateMetadata("Persian Corpus Renamed", "Updated description", "fa-IR");
            await datasets.UpdateAsync(first);
        }

        using (var scope = _factory.Services.CreateScope())
        {
            var datasets = scope.ServiceProvider.GetRequiredService<IDatasetRepository>();
            var loaded = await datasets.GetByIdAsync(projectId, datasetId);
            Assert.NotNull(loaded);
            Assert.Equal("Persian Corpus Renamed", loaded.Name);
            Assert.Equal("fa-ir", loaded.LanguageCode);

            loaded.MarkDeleted(DateTimeOffset.UtcNow, ownerId);
            await datasets.UpdateAsync(loaded);
        }

        using (var scope = _factory.Services.CreateScope())
        {
            var datasets = scope.ServiceProvider.GetRequiredService<IDatasetRepository>();

            Assert.Null(await datasets.GetByIdAsync(projectId, datasetId));
            Assert.False(await datasets.NameExistsAsync(projectId, "Persian Corpus Renamed"));

            var normal = await datasets.ListAsync(
                new DatasetListFilter(projectId, 1, 20, null, null, "name", false, false));
            Assert.Equal(1, normal.TotalCount);
            Assert.Equal(secondId, Assert.Single(normal.Items).Id);

            var audit = await datasets.ListAsync(
                new DatasetListFilter(projectId, 1, 20, null, null, "name", false, true));
            Assert.Equal(2, audit.TotalCount);
            Assert.Contains(audit.Items, dataset => dataset.Id == datasetId);

            var deleted = await datasets.ListAsync(
                new DatasetListFilter(projectId, 1, 20, null, null, "name", false, true));
            Assert.Equal(2, deleted.TotalCount);

            var auditById = await datasets.GetByIdIncludingDeletedAsync(projectId, datasetId);
            Assert.NotNull(auditById);
            Assert.True(auditById.IsDeleted);
            Assert.Equal(ownerId, auditById.DeletedByUserId);

            var deletedList = await datasets.ListDeletedAsync(1, 1000);
            var deletedItem = Assert.Single(deletedList.Items, item => item.Id == datasetId);
            Assert.Equal(ownerId, deletedItem.DeletedByUserId);

            // The soft-deleted name is free for reuse by a live dataset.
            var reused = Dataset.Create(projectId, "Persian Corpus Renamed", null, "fa");
            await datasets.AddAsync(reused);
        }
    }

    [Fact]
    public async Task DatasetRepository_HidesDatasetsOfSoftDeletedProjectFromNormalAndDeletedAuditList()
    {
        Guid projectId;
        Guid datasetId;

        using (var scope = _factory.Services.CreateScope())
        {
            var graph = await CreateGraphAsync(scope, "dataset-deleted-project");
            projectId = graph.ProjectId;
            datasetId = graph.Dataset.Id;

            var projects = scope.ServiceProvider.GetRequiredService<IResearchProjectRepository>();
            var project = await projects.GetByIdAsync(projectId);
            Assert.NotNull(project);
            project.MarkDeleted(DateTimeOffset.UtcNow, graph.OwnerId);
            await projects.UpdateAsync(project);
        }

        using (var scope = _factory.Services.CreateScope())
        {
            var projects = scope.ServiceProvider.GetRequiredService<IResearchProjectRepository>();
            var datasets = scope.ServiceProvider.GetRequiredService<IDatasetRepository>();

            Assert.Null(await projects.GetByIdAsync(projectId));
            Assert.NotNull(await projects.GetByIdIncludingDeletedAsync(projectId));

            Assert.Null(await datasets.GetByIdAsync(projectId, datasetId));

            var normal = await datasets.ListAsync(
                new DatasetListFilter(projectId, 1, 20, null, null, "name", false, false));
            Assert.Equal(0, normal.TotalCount);

            var deletedList = await datasets.ListDeletedAsync(1, 1000);
            Assert.DoesNotContain(deletedList.Items, dataset => dataset.Id == datasetId);

            var auditList = await datasets.ListAsync(
                new DatasetListFilter(projectId, 1, 20, null, null, "name", false, true));
            Assert.Contains(auditList.Items, dataset => dataset.Id == datasetId);

            Assert.NotNull(await datasets.GetByIdIncludingDeletedAsync(projectId, datasetId));
        }
    }

    [Fact]
    public async Task VersionRepository_ListsVisibleStatusesAndProjectsNumbersAndStatistics()
    {
        using var scope = _factory.Services.CreateScope();
        var ownerId = await DatasetIntegrationTestData.CreateUserAsync(scope, "dataset-versions");
        var project = await DatasetIntegrationTestData.CreateProjectAsync(scope, ownerId);
        var datasets = scope.ServiceProvider.GetRequiredService<IDatasetRepository>();
        var versions = scope.ServiceProvider.GetRequiredService<IDatasetVersionRepository>();
        var documents = scope.ServiceProvider.GetRequiredService<IDatasetDocumentRepository>();
        var assets = scope.ServiceProvider.GetRequiredService<IDatasetAssetRepository>();

        var dataset = Dataset.Create(project.Id, "Versioned Corpus", null, "fa");
        dataset.AllocateNextVersionNumber();
        var first = DatasetVersion.CreateDraft(dataset.Id, 1);
        first.MarkPublished(DateTimeOffset.UtcNow, ownerId);
        dataset.MarkActive();
        dataset.AllocateNextVersionNumber();
        var second = DatasetVersion.CreateDraft(dataset.Id, 2);
        await datasets.AddAsync(dataset);
        await versions.AddAsync(first);
        await versions.AddAsync(second);

        await documents.AddRangeAsync(
        [
            DatasetDocument.Create(second.Id, "first document", "d1"),
            DatasetDocument.Create(second.Id, "second document", "d2")
        ]);
        await assets.AddAsync(DatasetIntegrationTestData.CreateAsset(second.Id));

        var publishedOnly = await versions.ListAsync(new DatasetVersionListFilter(
            dataset.Id,
            null,
            new HashSet<DatasetVersionStatus> { DatasetVersionStatus.Published },
            1,
            20));
        Assert.Equal(1, publishedOnly.TotalCount);
        Assert.Equal(1, Assert.Single(publishedOnly.Items).VersionNumber);

        var allVisible = await versions.ListAsync(new DatasetVersionListFilter(
            dataset.Id,
            null,
            new HashSet<DatasetVersionStatus>
            {
                DatasetVersionStatus.Draft,
                DatasetVersionStatus.Published,
                DatasetVersionStatus.Discarded
            },
            1,
            20));
        Assert.Equal(2, allVisible.TotalCount);
        Assert.Equal(2, allVisible.Items[0].VersionNumber);
        Assert.Equal(1, allVisible.Items[1].VersionNumber);

        var draftOnly = await versions.ListAsync(new DatasetVersionListFilter(
            dataset.Id,
            DatasetVersionStatus.Draft,
            new HashSet<DatasetVersionStatus> { DatasetVersionStatus.Draft },
            1,
            20));
        Assert.Equal(1, draftOnly.TotalCount);
        Assert.Equal(2, draftOnly.Items[0].VersionNumber);

        Assert.True(await versions.HasDraftAsync(dataset.Id));
        Assert.Equal(2, (await versions.GetDraftAsync(dataset.Id))?.VersionNumber);
        Assert.Equal(1, (await versions.GetLatestPublishedAsync(dataset.Id))?.VersionNumber);
        Assert.Equal(2, (await versions.GetByNumberAsync(dataset.Id, 2))?.VersionNumber);

        var numbers = await versions.GetVersionNumbersAsync(dataset.Id);
        Assert.Equal(2, numbers.DraftVersionNumber);
        Assert.Equal(1, numbers.LatestPublishedVersionNumber);

        var statistics = await versions.GetStatisticsAsync(second.Id);
        Assert.Equal(2, statistics.DocumentCount);
        Assert.Equal(1, statistics.AssetCount);
        Assert.Equal("first document".Length + "second document".Length, statistics.TotalCharacterCount);
    }

    [Fact]
    public async Task DocumentAssetValidationAndActivityRepositories_WorkWithRelationships()
    {
        using var scope = _factory.Services.CreateScope();
        var graph = await CreateGraphAsync(scope, "dataset-children");
        var version = graph.Version;

        var documents = scope.ServiceProvider.GetRequiredService<IDatasetDocumentRepository>();
        var assets = scope.ServiceProvider.GetRequiredService<IDatasetAssetRepository>();
        var validation = scope.ServiceProvider.GetRequiredService<IDatasetValidationRepository>();
        var activities = scope.ServiceProvider.GetRequiredService<IDatasetActivityRepository>();

        var firstDocument = DatasetDocument.Create(version.Id, "first text", "ext-1", "Title one");
        var secondDocument = DatasetDocument.Create(version.Id, "second text", "ext-2", "Title two");
        await documents.AddRangeAsync([firstDocument, secondDocument]);

        Assert.Equal(2, (await documents.ListByVersionAsync(version.Id)).Count);
        Assert.Equal(2, (await documents.ListAsync(version.Id, 1, 20, null)).TotalCount);
        Assert.Equal(firstDocument.Id, Assert.Single((await documents.ListAsync(version.Id, 1, 20, "Title one")).Items).Id);
        Assert.Equal(secondDocument.Id, Assert.Single((await documents.ListAsync(version.Id, 1, 20, "ext-2")).Items).Id);
        Assert.True(await documents.ExternalIdExistsAsync(version.Id, "ext-1"));
        Assert.False(await documents.ExternalIdExistsAsync(version.Id, "ext-1", firstDocument.Id));
        Assert.False(await documents.ExternalIdExistsAsync(version.Id, "missing"));

        firstDocument.Update("ext-1", "Updated title", "updated text");
        await documents.UpdateAsync(firstDocument);
        var reloadedDocument = await documents.GetByIdAsync(version.Id, firstDocument.Id);
        Assert.NotNull(reloadedDocument);
        Assert.Equal("updated text", reloadedDocument.Text);
        Assert.Equal(DatasetDocument.ComputeTextHash("updated text"), reloadedDocument.TextHash);
        Assert.Null(await documents.GetByIdAsync(version.Id, Guid.CreateVersion7()));

        await documents.RemoveAsync(secondDocument);
        Assert.Single(await documents.ListByVersionAsync(version.Id));

        var firstAsset = DatasetIntegrationTestData.CreateAsset(version.Id);
        var secondAsset = DatasetIntegrationTestData.CreateAsset(version.Id);
        await assets.AddAsync(firstAsset);
        await assets.AddAsync(secondAsset);
        Assert.Equal(2, (await assets.ListByVersionAsync(version.Id)).Count);
        Assert.Equal(2, (await assets.ListAsync(version.Id, 1, 20)).TotalCount);
        Assert.NotNull(await assets.GetByIdAsync(version.Id, firstAsset.Id));
        await assets.RemoveAsync(secondAsset);
        Assert.Single(await assets.ListByVersionAsync(version.Id));

        Assert.Equal(1, await validation.GetNextRunNumberAsync(version.Id));
        var run1 = DatasetValidationRun.Create(
            version.Id,
            1,
            version.ContentRevision,
            1,
            1,
            "updated text".Length,
            0,
            1,
            DateTimeOffset.UtcNow,
            graph.OwnerId);
        var issue1 = DatasetValidationIssue.Create(
            run1.Id,
            ValidationSeverity.Warning,
            DatasetValidationCodes.MetadataCitationMissing,
            "Citation is missing.");
        await validation.AddAsync(run1, [issue1]);

        Assert.Equal(2, await validation.GetNextRunNumberAsync(version.Id));
        var run2 = DatasetValidationRun.Create(
            version.Id,
            2,
            version.ContentRevision,
            1,
            1,
            "updated text".Length,
            0,
            0,
            DateTimeOffset.UtcNow.AddSeconds(1),
            graph.OwnerId);
        await validation.AddAsync(run2, []);

        Assert.Equal(run2.Id, (await validation.GetLatestAsync(version.Id))?.Id);
        Assert.Equal(run1.Id, (await validation.GetAsync(version.Id, run1.Id))?.Id);
        Assert.Null(await validation.GetAsync(version.Id, Guid.CreateVersion7()));
        Assert.Equal(issue1.Id, Assert.Single(await validation.ListIssuesAsync(run1.Id)).Id);

        var runPage = await validation.ListAsync(version.Id, 1, 20);
        Assert.Equal(2, runPage.TotalCount);
        Assert.Equal(run2.Id, runPage.Items[0].Id);
        Assert.Equal(run1.Id, runPage.Items[1].Id);

        var older = DatasetActivity.Create(
            graph.Dataset.Id,
            graph.OwnerId,
            DatasetActivityType.DatasetCreated,
            "Dataset created.",
            DateTimeOffset.UtcNow.AddMinutes(-1));
        var newer = DatasetActivity.Create(
            graph.Dataset.Id,
            graph.OwnerId,
            DatasetActivityType.DatasetUpdated,
            "Dataset updated.",
            DateTimeOffset.UtcNow);
        await activities.AddAsync(older);
        await activities.AddAsync(newer);

        var activityPage = await activities.ListAsync(graph.Dataset.Id, 1, 1);
        Assert.Equal(2, activityPage.TotalCount);
        Assert.Equal(newer.Id, Assert.Single(activityPage.Items).Id);
    }

    [Fact]
    public async Task UniqueIndexes_ThrowConflictException()
    {
        // Duplicate live dataset name in one project.
        using (var scope = _factory.Services.CreateScope())
        {
            var graph = await CreateGraphAsync(scope, "unique-dataset-name");
            var datasets = scope.ServiceProvider.GetRequiredService<IDatasetRepository>();
            var duplicateName = Dataset.Create(graph.ProjectId, graph.Dataset.Name, null, "fa");
            await Assert.ThrowsAsync<ConflictException>(() => datasets.AddAsync(duplicateName));
        }

        // Duplicate version number for one dataset.
        using (var scope = _factory.Services.CreateScope())
        {
            var graph = await CreateGraphAsync(scope, "unique-version-number");
            var datasets = scope.ServiceProvider.GetRequiredService<IDatasetRepository>();
            var versions = scope.ServiceProvider.GetRequiredService<IDatasetVersionRepository>();
            var dataset = await datasets.GetByIdAsync(graph.ProjectId, graph.Dataset.Id);
            Assert.NotNull(dataset);
            var version = await versions.GetByNumberAsync(dataset.Id, 1);
            Assert.NotNull(version);
            version.MarkPublished(DateTimeOffset.UtcNow, graph.OwnerId);
            await versions.UpdateAsync(version);

            var duplicateVersion = DatasetVersion.CreateDraft(dataset.Id, 1);
            await Assert.ThrowsAsync<ConflictException>(() => versions.AddAsync(duplicateVersion));
        }

        // Second Draft version for one dataset.
        using (var scope = _factory.Services.CreateScope())
        {
            var graph = await CreateGraphAsync(scope, "unique-draft");
            var versions = scope.ServiceProvider.GetRequiredService<IDatasetVersionRepository>();
            var secondDraft = DatasetVersion.CreateDraft(graph.Dataset.Id, 2);
            await Assert.ThrowsAsync<ConflictException>(() => versions.AddAsync(secondDraft));
        }

        // Duplicate non-null ExternalId inside one version.
        using (var scope = _factory.Services.CreateScope())
        {
            var graph = await CreateGraphAsync(scope, "unique-external-id");
            var documents = scope.ServiceProvider.GetRequiredService<IDatasetDocumentRepository>();
            await documents.AddRangeAsync([DatasetDocument.Create(graph.Version.Id, "one", "dup-id")]);
            await Assert.ThrowsAsync<ConflictException>(() =>
                documents.AddRangeAsync([DatasetDocument.Create(graph.Version.Id, "two", "dup-id")]));
        }

        // Duplicate storage provider/key.
        using (var scope = _factory.Services.CreateScope())
        {
            var graph = await CreateGraphAsync(scope, "unique-storage-key");
            var assets = scope.ServiceProvider.GetRequiredService<IDatasetAssetRepository>();
            var key = DatasetIntegrationTestData.NewStorageKey();
            await assets.AddAsync(DatasetIntegrationTestData.CreateAsset(graph.Version.Id, key));
            await Assert.ThrowsAsync<ConflictException>(() =>
                assets.AddAsync(DatasetIntegrationTestData.CreateAsset(graph.Version.Id, key)));
        }

        // Duplicate validation run number.
        using (var scope = _factory.Services.CreateScope())
        {
            var graph = await CreateGraphAsync(scope, "unique-run-number");
            var validation = scope.ServiceProvider.GetRequiredService<IDatasetValidationRepository>();
            var run1 = DatasetValidationRun.Create(
                graph.Version.Id,
                1,
                graph.Version.ContentRevision,
                0,
                0,
                0,
                0,
                0,
                DateTimeOffset.UtcNow,
                graph.OwnerId);
            await validation.AddAsync(run1, []);
            var duplicateRun = DatasetValidationRun.Create(
                graph.Version.Id,
                1,
                graph.Version.ContentRevision,
                0,
                0,
                0,
                0,
                0,
                DateTimeOffset.UtcNow,
                graph.OwnerId);
            await Assert.ThrowsAsync<ConflictException>(() => validation.AddAsync(duplicateRun, []));
        }
    }

    [Fact]
    public async Task ConcurrentVersionAllocation_IsSerializedByProjectLock()
    {
        Guid projectId;
        Guid datasetId;

        using (var scope = _factory.Services.CreateScope())
        {
            var graph = await CreateGraphAsync(scope, "dataset-concurrent-version");
            projectId = graph.ProjectId;
            datasetId = graph.Dataset.Id;

            var datasets = scope.ServiceProvider.GetRequiredService<IDatasetRepository>();
            var versions = scope.ServiceProvider.GetRequiredService<IDatasetVersionRepository>();
            var dataset = await datasets.GetByIdAsync(projectId, datasetId);
            var version = await versions.GetByNumberAsync(datasetId, 1);
            Assert.NotNull(dataset);
            Assert.NotNull(version);

            version.MarkPublished(DateTimeOffset.UtcNow, graph.OwnerId);
            dataset.MarkActive();
            await versions.UpdateAsync(version);
            await datasets.UpdateAsync(dataset);
        }

        var successes = 0;
        var conflicts = 0;

        async Task AttemptAsync(bool holdLock)
        {
            using var scope = _factory.Services.CreateScope();
            var workflow = scope.ServiceProvider.GetRequiredService<IProjectWorkflowExecutor>();
            var datasets = scope.ServiceProvider.GetRequiredService<IDatasetRepository>();
            var versions = scope.ServiceProvider.GetRequiredService<IDatasetVersionRepository>();

            try
            {
                await workflow.ExecuteWithProjectLockAsync(
                    projectId,
                    async ct =>
                    {
                        if (holdLock)
                        {
                            await Task.Delay(150, ct);
                        }

                        var dataset = await datasets.GetByIdAsync(projectId, datasetId, ct)
                            ?? throw new InvalidOperationException("Dataset missing.");

                        if (await versions.HasDraftAsync(datasetId, ct))
                        {
                            throw new ConflictException("A draft version already exists.");
                        }

                        var versionNumber = dataset.AllocateNextVersionNumber();
                        var version = DatasetVersion.CreateDraft(dataset.Id, versionNumber);
                        await datasets.UpdateAsync(dataset, ct);
                        await versions.AddAsync(version, ct);
                        return versionNumber;
                    });
                Interlocked.Increment(ref successes);
            }
            catch (ConflictException)
            {
                Interlocked.Increment(ref conflicts);
            }
        }

        await Task.WhenAll(AttemptAsync(holdLock: true), AttemptAsync(holdLock: false));

        Assert.Equal(1, successes);
        Assert.Equal(1, conflicts);

        using (var scope = _factory.Services.CreateScope())
        {
            var datasets = scope.ServiceProvider.GetRequiredService<IDatasetRepository>();
            var versions = scope.ServiceProvider.GetRequiredService<IDatasetVersionRepository>();
            var dataset = await datasets.GetByIdAsync(projectId, datasetId);
            Assert.NotNull(dataset);
            Assert.Equal(2, dataset.LatestVersionNumber);

            var all = await versions.ListAsync(new DatasetVersionListFilter(
                datasetId,
                null,
                new HashSet<DatasetVersionStatus>
                {
                    DatasetVersionStatus.Draft,
                    DatasetVersionStatus.Published,
                    DatasetVersionStatus.Discarded
                },
                1,
                20));
            Assert.Equal(2, all.TotalCount);
            Assert.Contains(all.Items, version => version.VersionNumber == 2 &&
                                                  version.Status == DatasetVersionStatus.Draft);
        }
    }

    [Fact]
    public async Task ProjectLockedTransaction_RollsBackWhenOperationThrows()
    {
        Guid projectId;
        var duplicateName = $"Rollback dataset {Guid.NewGuid():N}";

        using (var scope = _factory.Services.CreateScope())
        {
            var ownerId = await DatasetIntegrationTestData.CreateUserAsync(scope, "dataset-rollback");
            var project = await DatasetIntegrationTestData.CreateProjectAsync(scope, ownerId);
            projectId = project.Id;

            var workflow = scope.ServiceProvider.GetRequiredService<IProjectWorkflowExecutor>();
            var datasets = scope.ServiceProvider.GetRequiredService<IDatasetRepository>();
            var dataset = Dataset.Create(projectId, duplicateName, null, "fa");

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                workflow.ExecuteWithProjectLockAsync<int>(
                    projectId,
                    async ct =>
                    {
                        await datasets.AddAsync(dataset, ct);
                        throw new InvalidOperationException("Simulated failure after insert.");
                    }));
        }

        using (var scope = _factory.Services.CreateScope())
        {
            var datasets = scope.ServiceProvider.GetRequiredService<IDatasetRepository>();
            Assert.False(await datasets.NameExistsAsync(projectId, duplicateName));
            var page = await datasets.ListAsync(
                new DatasetListFilter(projectId, 1, 20, null, null, "name", false, false));
            Assert.Equal(0, page.TotalCount);
        }
    }

    [Fact]
    public async Task Migration_CreatesSevenDatasetTablesAndIndexesWhilePreservingPhase3Tables()
    {
        using var scope = _factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ZabanLabDbContext>();
        var connection = dbContext.Database.GetDbConnection();
        var wasClosed = connection.State != ConnectionState.Open;

        if (wasClosed)
        {
            await connection.OpenAsync();
        }

        try
        {
            var tables = new HashSet<string>(StringComparer.Ordinal);

            await using (var command = connection.CreateCommand())
            {
                command.CommandText =
                    "SELECT table_name FROM information_schema.tables WHERE table_schema = 'public'";
                await using var reader = await command.ExecuteReaderAsync();

                while (await reader.ReadAsync())
                {
                    tables.Add(reader.GetString(0));
                }
            }

            foreach (var expected in new[]
                     {
                         "datasets",
                         "dataset_versions",
                         "dataset_documents",
                         "dataset_assets",
                         "dataset_validation_runs",
                         "dataset_validation_issues",
                         "dataset_activities"
                     })
            {
                Assert.Contains(expected, tables);
            }

            foreach (var phase3 in new[]
                     {
                         "users",
                         "research_projects",
                         "project_members",
                         "project_reviews",
                         "project_activities",
                         "text_analysis_records",
                         "ai_models",
                         "api_keys",
                         "evaluation_runs",
                         "refresh_tokens"
                     })
            {
                Assert.Contains(phase3, tables);
            }

            var indexes = new Dictionary<string, string>(StringComparer.Ordinal);

            await using (var command = connection.CreateCommand())
            {
                command.CommandText =
                    "SELECT indexname, indexdef FROM pg_indexes WHERE schemaname = 'public'";
                await using var reader = await command.ExecuteReaderAsync();

                while (await reader.ReadAsync())
                {
                    indexes[reader.GetString(0)] = reader.GetString(1);
                }
            }

            Assert.Contains("UNIQUE", indexes["IX_datasets_ProjectId_Name"]);
            Assert.Contains("IsDeleted", indexes["IX_datasets_ProjectId_Name"]);
            Assert.Contains("UNIQUE", indexes["IX_dataset_versions_DatasetId_VersionNumber"]);
            Assert.Contains("UNIQUE", indexes["IX_dataset_versions_DatasetId"]);
            Assert.Contains("Draft", indexes["IX_dataset_versions_DatasetId"]);
            Assert.Contains("UNIQUE", indexes["IX_dataset_documents_DatasetVersionId_ExternalId"]);
            Assert.Contains("ExternalId", indexes["IX_dataset_documents_DatasetVersionId_ExternalId"]);
            Assert.Contains("UNIQUE", indexes["IX_dataset_assets_StorageProvider_StorageKey"]);
            Assert.Contains("UNIQUE", indexes["IX_dataset_validation_runs_DatasetVersionId_RunNumber"]);
            Assert.Contains("IX_dataset_validation_issues_ValidationRunId", indexes.Keys);
            Assert.Contains("IX_dataset_activities_DatasetId_CreatedAtUtc", indexes.Keys);

            await using (var command = connection.CreateCommand())
            {
                command.CommandText =
                    "SELECT \"MigrationId\" FROM \"__EFMigrationsHistory\" WHERE \"MigrationId\" LIKE '%_AddDatasets'";
                var migrationId = await command.ExecuteScalarAsync();
                Assert.Equal("20261224212939_AddDatasets", migrationId);
            }
        }
        finally
        {
            if (wasClosed)
            {
                await connection.CloseAsync();
            }
        }
    }
}
