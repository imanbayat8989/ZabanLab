using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Modules.Datasets.Assets;
using ZabanLab.Application.Modules.Datasets.Assets.DeleteDatasetAsset;
using ZabanLab.Application.Modules.Datasets.Assets.UploadDatasetAsset;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Domain.Modules.Datasets;
using ZabanLab.Domain.Modules.Identity;
using ZabanLab.Infrastructure.Persistence;
using ZabanLab.Infrastructure.Storage;
using ZabanLab.IntegrationTests.TestSupport;

namespace ZabanLab.IntegrationTests.Storage;

[Collection(PostgresCollection.Name)]
public sealed class DatasetAssetStorageIntegrationTests
{
    private readonly PostgresApiFactory _factory;

    public DatasetAssetStorageIntegrationTests(PostgresApiFactory factory)
    {
        _factory = factory;
    }

    private static DatasetAssetUploadOptions CreateUploadOptions(long maxFileSizeBytes = 1024) =>
        new()
        {
            MaxFileSizeBytes = maxFileSizeBytes,
            AllowedExtensions = new HashSet<string>(
                DatasetAssetUploadOptions.DefaultAllowedExtensions,
                StringComparer.OrdinalIgnoreCase)
        };

    private static string Sha256Hex(byte[] bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    [Fact]
    public async Task UploadAndDeleteAsset_WithLocalStorage_PersistsMetadataAndDeletesFileAfterCommit()
    {
        using var workspace = new StorageTestWorkspace();
        var clock = new TestClock();
        using var scope = _factory.Services.CreateScope();

        var ownerId = await DatasetIntegrationTestData.CreateUserAsync(scope, "asset-roundtrip");
        var project = await DatasetIntegrationTestData.CreateProjectAsync(scope, ownerId);
        var (dataset, version) = await DatasetIntegrationTestData.CreateDatasetAsync(scope, project.Id);

        var datasets = scope.ServiceProvider.GetRequiredService<IDatasetRepository>();
        var versions = scope.ServiceProvider.GetRequiredService<IDatasetVersionRepository>();
        var assets = scope.ServiceProvider.GetRequiredService<IDatasetAssetRepository>();
        var activities = scope.ServiceProvider.GetRequiredService<IDatasetActivityRepository>();
        var projects = scope.ServiceProvider.GetRequiredService<IResearchProjectRepository>();
        var members = scope.ServiceProvider.GetRequiredService<IProjectMemberRepository>();
        var workflow = scope.ServiceProvider.GetRequiredService<IProjectWorkflowExecutor>();
        var dbContext = scope.ServiceProvider.GetRequiredService<ZabanLabDbContext>();
        var storage = workspace.CreateStorage(workspace.CreateOptions(maxFileSizeBytes: 1024), clock, dbContext);
        var currentUser = new TestCurrentUser(ownerId, RoleNames.Administrator);
        var uploadOptions = CreateUploadOptions();

        var uploadHandler = new UploadDatasetAssetCommandHandler(
            datasets,
            versions,
            assets,
            activities,
            storage,
            uploadOptions,
            projects,
            members,
            workflow,
            currentUser,
            clock);

        var bytes = Encoding.UTF8.GetBytes("id,text\n1,سلام دنیا\n");
        var uploaded = await uploadHandler.Handle(
            new UploadDatasetAssetCommand(
                project.Id,
                dataset.Id,
                1,
                DatasetAssetType.CorpusFile,
                "corpus.csv",
                new MemoryStream(bytes)),
            CancellationToken.None);

        Assert.Equal("CorpusFile", uploaded.AssetType);
        Assert.Equal("corpus.csv", uploaded.FileName);
        Assert.Equal("text/csv; charset=utf-8", uploaded.ContentType);
        Assert.Equal(bytes.Length, uploaded.SizeBytes);
        Assert.Equal(Sha256Hex(bytes), uploaded.Sha256Hash);
        Assert.Equal("local", uploaded.StorageProvider);

        var asset = await assets.GetByIdAsync(version.Id, uploaded.Id);
        Assert.NotNull(asset);
        Assert.Matches(@"^assets/2026/12/[0-9a-f]{32}\.csv$", asset.StorageKey);
        Assert.True(File.Exists(workspace.GetPhysicalPath(asset.StorageKey)));

        var versionAfterUpload = await versions.GetByNumberAsync(dataset.Id, 1);
        Assert.NotNull(versionAfterUpload);
        Assert.Equal(2, versionAfterUpload.ContentRevision);
        var activityAfterUpload = await activities.ListAsync(dataset.Id, 1, 20);
        Assert.Contains(activityAfterUpload.Items, item => item.Type == DatasetActivityType.AssetUploaded);

        var deleteHandler = new DeleteDatasetAssetCommandHandler(
            datasets,
            versions,
            assets,
            activities,
            storage,
            projects,
            members,
            workflow,
            currentUser,
            clock);

        await deleteHandler.Handle(
            new DeleteDatasetAssetCommand(project.Id, dataset.Id, 1, uploaded.Id),
            CancellationToken.None);

        Assert.Null(await assets.GetByIdAsync(version.Id, uploaded.Id));
        Assert.False(File.Exists(workspace.GetPhysicalPath(asset.StorageKey)));

        var versionAfterDelete = await versions.GetByNumberAsync(dataset.Id, 1);
        Assert.NotNull(versionAfterDelete);
        Assert.Equal(3, versionAfterDelete.ContentRevision);
        var activityAfterDelete = await activities.ListAsync(dataset.Id, 1, 20);
        Assert.Contains(activityAfterDelete.Items, item => item.Type == DatasetActivityType.AssetRemoved);
    }

    [Fact]
    public async Task UploadAsset_CompensatesByDeletingSavedFileWhenDatabaseWorkflowFails()
    {
        using var workspace = new StorageTestWorkspace();
        var clock = new TestClock();
        using var scope = _factory.Services.CreateScope();

        var ownerId = await DatasetIntegrationTestData.CreateUserAsync(scope, "asset-compensation");
        var project = await DatasetIntegrationTestData.CreateProjectAsync(scope, ownerId);
        var (dataset, version) = await DatasetIntegrationTestData.CreateDatasetAsync(scope, project.Id);

        var datasets = scope.ServiceProvider.GetRequiredService<IDatasetRepository>();
        var versions = scope.ServiceProvider.GetRequiredService<IDatasetVersionRepository>();
        var assets = scope.ServiceProvider.GetRequiredService<IDatasetAssetRepository>();
        var activities = scope.ServiceProvider.GetRequiredService<IDatasetActivityRepository>();
        var projects = scope.ServiceProvider.GetRequiredService<IResearchProjectRepository>();
        var members = scope.ServiceProvider.GetRequiredService<IProjectMemberRepository>();
        var storage = workspace.CreateStorage(workspace.CreateOptions(maxFileSizeBytes: 1024), clock);
        var currentUser = new TestCurrentUser(ownerId, RoleNames.Administrator);

        var handler = new UploadDatasetAssetCommandHandler(
            datasets,
            versions,
            assets,
            activities,
            storage,
            CreateUploadOptions(),
            projects,
            members,
            new ThrowingWorkflowExecutor(),
            currentUser,
            clock);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            handler.Handle(
                new UploadDatasetAssetCommand(
                    project.Id,
                    dataset.Id,
                    1,
                    DatasetAssetType.CorpusFile,
                    "corpus.csv",
                    new MemoryStream(Encoding.UTF8.GetBytes("id,text\n1,data\n"))),
                CancellationToken.None));

        if (Directory.Exists(workspace.StorageRoot))
        {
            Assert.Empty(Directory.GetFiles(workspace.StorageRoot, "*", SearchOption.AllDirectories));
        }

        Assert.Empty(await assets.ListByVersionAsync(version.Id));
    }

    [Fact]
    public async Task UploadAsset_RejectsInvalidUtf8AndDisallowedFileTypeWithoutStoringFiles()
    {
        using var workspace = new StorageTestWorkspace();
        var clock = new TestClock();
        using var scope = _factory.Services.CreateScope();

        var ownerId = await DatasetIntegrationTestData.CreateUserAsync(scope, "asset-invalid");
        var project = await DatasetIntegrationTestData.CreateProjectAsync(scope, ownerId);
        var (dataset, _) = await DatasetIntegrationTestData.CreateDatasetAsync(scope, project.Id);

        var datasets = scope.ServiceProvider.GetRequiredService<IDatasetRepository>();
        var versions = scope.ServiceProvider.GetRequiredService<IDatasetVersionRepository>();
        var assets = scope.ServiceProvider.GetRequiredService<IDatasetAssetRepository>();
        var activities = scope.ServiceProvider.GetRequiredService<IDatasetActivityRepository>();
        var projects = scope.ServiceProvider.GetRequiredService<IResearchProjectRepository>();
        var members = scope.ServiceProvider.GetRequiredService<IProjectMemberRepository>();
        var workflow = scope.ServiceProvider.GetRequiredService<IProjectWorkflowExecutor>();
        var storage = workspace.CreateStorage(workspace.CreateOptions(maxFileSizeBytes: 1024), clock);
        var currentUser = new TestCurrentUser(ownerId, RoleNames.Administrator);

        var handler = new UploadDatasetAssetCommandHandler(
            datasets,
            versions,
            assets,
            activities,
            storage,
            CreateUploadOptions(),
            projects,
            members,
            workflow,
            currentUser,
            clock);

        await Assert.ThrowsAsync<RequestValidationException>(() =>
            handler.Handle(
                new UploadDatasetAssetCommand(
                    project.Id,
                    dataset.Id,
                    1,
                    DatasetAssetType.CorpusFile,
                    "bad.txt",
                    new MemoryStream([0xFF, 0xFE, 0xFD])),
                CancellationToken.None));

        await Assert.ThrowsAsync<RequestValidationException>(() =>
            handler.Handle(
                new UploadDatasetAssetCommand(
                    project.Id,
                    dataset.Id,
                    1,
                    DatasetAssetType.CorpusFile,
                    "payload.exe",
                    new MemoryStream(Encoding.UTF8.GetBytes("MZ"))),
                CancellationToken.None));

        if (Directory.Exists(workspace.StorageRoot))
        {
            Assert.Empty(Directory.GetFiles(workspace.StorageRoot, "*", SearchOption.AllDirectories));
        }
    }

    [Fact]
    public async Task CleanupOrphans_RespectsGraceAndPreservesReferencedFilesIncludingSoftDeletedDatasets()
    {
        using var workspace = new StorageTestWorkspace();
        var clock = new TestClock();
        using var scope = _factory.Services.CreateScope();

        var ownerId = await DatasetIntegrationTestData.CreateUserAsync(scope, "orphan-cleanup");
        var project = await DatasetIntegrationTestData.CreateProjectAsync(scope, ownerId);
        var graph = await DatasetIntegrationTestData.CreateDatasetAsync(scope, project.Id);
        var deletedGraph = await DatasetIntegrationTestData.CreateDatasetAsync(scope, project.Id);
        var datasets = scope.ServiceProvider.GetRequiredService<IDatasetRepository>();
        var versions = scope.ServiceProvider.GetRequiredService<IDatasetVersionRepository>();
        var assets = scope.ServiceProvider.GetRequiredService<IDatasetAssetRepository>();
        var dbContext = scope.ServiceProvider.GetRequiredService<ZabanLabDbContext>();
        var storage = workspace.CreateStorage(workspace.CreateOptions(orphanGraceHours: 1), clock, dbContext);

        async Task<StoredFile> SaveAsync(string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            return await storage.SaveAsync(
                new MemoryStream(bytes),
                new FileStorageWriteOptions(".csv", "text/csv; charset=utf-8", 1024));
        }

        async Task<DatasetAsset> AddAssetAsync(Guid versionId, StoredFile stored)
        {
            var asset = DatasetAsset.Create(
                versionId,
                DatasetAssetType.CorpusFile,
                "data.csv",
                "text/csv; charset=utf-8",
                stored.SizeBytes,
                stored.Sha256Hash,
                stored.ProviderName,
                stored.StorageKey);
            await assets.AddAsync(asset);
            return asset;
        }

        var liveReferencedOld = await SaveAsync("live referenced old");
        await AddAssetAsync(graph.Version.Id, liveReferencedOld);

        var deletedReferencedOld = await SaveAsync("deleted referenced old");
        await AddAssetAsync(deletedGraph.Version.Id, deletedReferencedOld);
        var loadedDeletedDataset = await datasets.GetByIdAsync(project.Id, deletedGraph.Dataset.Id);
        Assert.NotNull(loadedDeletedDataset);
        loadedDeletedDataset.MarkDeleted(clock.UtcNow, ownerId);
        await datasets.UpdateAsync(loadedDeletedDataset);

        var orphanOld = await SaveAsync("orphan old");
        var orphanRecent = await SaveAsync("orphan recent");

        var oldTimestamp = clock.UtcNow.AddHours(-2).UtcDateTime;
        File.SetLastWriteTimeUtc(workspace.GetPhysicalPath(liveReferencedOld.StorageKey), oldTimestamp);
        File.SetLastWriteTimeUtc(workspace.GetPhysicalPath(deletedReferencedOld.StorageKey), oldTimestamp);
        File.SetLastWriteTimeUtc(workspace.GetPhysicalPath(orphanOld.StorageKey), oldTimestamp);

        var tempDirectory = Path.Combine(workspace.StorageRoot, ".tmp");
        Directory.CreateDirectory(tempDirectory);
        var oldTempFile = Path.Combine(tempDirectory, $"{Guid.NewGuid():N}.tmp");
        var recentTempFile = Path.Combine(tempDirectory, $"{Guid.NewGuid():N}.tmp");
        await File.WriteAllTextAsync(oldTempFile, "old partial upload");
        await File.WriteAllTextAsync(recentTempFile, "recent partial upload");
        File.SetLastWriteTimeUtc(oldTempFile, oldTimestamp);

        var result = await storage.CleanupOrphansAsync();

        Assert.Equal(6, result.ScannedFiles);
        Assert.Equal(2, result.DeletedFiles);
        Assert.Equal(0, result.FailedDeletes);

        Assert.True(File.Exists(workspace.GetPhysicalPath(liveReferencedOld.StorageKey)));
        Assert.True(File.Exists(workspace.GetPhysicalPath(deletedReferencedOld.StorageKey)));
        Assert.False(File.Exists(workspace.GetPhysicalPath(orphanOld.StorageKey)));
        Assert.True(File.Exists(workspace.GetPhysicalPath(orphanRecent.StorageKey)));
        Assert.False(File.Exists(oldTempFile));
        Assert.True(File.Exists(recentTempFile));
    }

    private sealed class ThrowingWorkflowExecutor : IProjectWorkflowExecutor
    {
        public Task<T> ExecuteWithProjectLockAsync<T>(
            Guid projectId,
            Func<CancellationToken, Task<T>> operation,
            CancellationToken cancellationToken = default) =>
            Task.FromException<T>(new InvalidOperationException("Simulated database workflow failure."));

        public Task<T> ExecuteInTransactionAsync<T>(
            Func<CancellationToken, Task<T>> operation,
            CancellationToken cancellationToken = default) =>
            Task.FromException<T>(new InvalidOperationException("Simulated database workflow failure."));
    }
}
