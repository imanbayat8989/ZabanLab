using System.Reflection;
using System.Text;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Modules.Datasets.Assets.DeleteDatasetAsset;
using ZabanLab.Application.Modules.Datasets.Assets.DownloadDatasetAsset;
using ZabanLab.Application.Modules.Datasets.Assets.GetDatasetAsset;
using ZabanLab.Application.Modules.Datasets.Assets.ListDatasetAssets;
using ZabanLab.Application.Modules.Datasets.Assets.UploadDatasetAsset;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Domain.Modules.Datasets;
using ZabanLab.Domain.Modules.Projects;
using ZabanLab.UnitTests.TestDoubles;

namespace ZabanLab.UnitTests.Application;

public sealed class DatasetAssetHandlerTests
{
    private static UploadDatasetAssetCommandHandler UploadHandler(
        DatasetTestContext context,
        FakeCurrentUser user,
        DatasetAssetUploadOptions? options = null) =>
        new(
            context.Datasets,
            context.Versions,
            context.Assets,
            context.Activities,
            context.Storage,
            options ?? context.UploadOptions,
            context.Projects,
            context.Members,
            context.Workflow,
            user,
            context.Clock);

    private static ListDatasetAssetsQueryHandler ListHandler(
        DatasetTestContext context,
        FakeCurrentUser user) =>
        new(
            context.Datasets,
            context.Versions,
            context.Assets,
            context.Projects,
            context.Members,
            user);

    private static GetDatasetAssetQueryHandler GetHandler(
        DatasetTestContext context,
        FakeCurrentUser user) =>
        new(
            context.Datasets,
            context.Versions,
            context.Assets,
            context.Projects,
            context.Members,
            user);

    private static DeleteDatasetAssetCommandHandler DeleteHandler(
        DatasetTestContext context,
        FakeCurrentUser user) =>
        new(
            context.Datasets,
            context.Versions,
            context.Assets,
            context.Activities,
            context.Storage,
            context.Projects,
            context.Members,
            context.Workflow,
            user,
            context.Clock);

    private static DownloadDatasetAssetQueryHandler DownloadHandler(
        DatasetTestContext context,
        FakeCurrentUser user) =>
        new(
            context.Datasets,
            context.Versions,
            context.Assets,
            context.Storage,
            context.Projects,
            context.Members,
            user);

    private static MemoryStream Utf8(string text) =>
        new(Encoding.UTF8.GetBytes(text));

    [Fact]
    public async Task UploadAsset_ValidCsvStoresMetadataRevisionAndActivityWithoutDocuments()
    {
        var context = new DatasetTestContext();
        const string csv = "a,b\n1,2\n";
        using var content = Utf8(csv);

        var result = await UploadHandler(context, context.Collaborator).Handle(
            new UploadDatasetAssetCommand(
                context.Project.Id,
                context.Dataset.Id,
                1,
                DatasetAssetType.CorpusFile,
                "uploads/داده.CSV",
                content),
            CancellationToken.None);

        Assert.Equal("CorpusFile", result.AssetType);
        Assert.Equal("داده.CSV", result.FileName);
        Assert.Equal("text/csv; charset=utf-8", result.ContentType);
        Assert.Equal(Encoding.UTF8.GetByteCount(csv), result.SizeBytes);
        Assert.Equal(64, result.Sha256Hash.Length);
        Assert.Equal(result.Sha256Hash.ToLowerInvariant(), result.Sha256Hash);
        Assert.Equal("local", result.StorageProvider);
        Assert.Null(typeof(DatasetAssetDto).GetProperty("StorageKey"));

        var asset = Assert.Single(context.Assets.Assets);
        var stored = Assert.Single(context.Storage.Files);
        Assert.Matches("^assets/[0-9]{4}/[0-9]{2}/[0-9a-f]{32}\\.csv$", stored.Key);
        Assert.Equal(stored.Value, Encoding.UTF8.GetBytes(csv));
        Assert.Equal(2, context.Version.ContentRevision);
        Assert.Empty(context.Documents.Documents);
        Assert.Contains(context.Activities.Activities, activity =>
            activity.Type == DatasetActivityType.AssetUploaded);
        Assert.All(context.Activities.Activities, activity =>
            Assert.DoesNotContain(asset.StorageKey, activity.Summary));
        Assert.Equal(1, context.Workflow.ProjectLockCalls);
    }

    [Fact]
    public async Task UploadAsset_AcceptsValidZipMagicAndJsonlStart()
    {
        var context = new DatasetTestContext();
        using var zip = new MemoryStream([0x50, 0x4B, 0x03, 0x04, 1, 2, 3]);
        var zipResult = await UploadHandler(context, context.Owner).Handle(
            new UploadDatasetAssetCommand(
                context.Project.Id,
                context.Dataset.Id,
                1,
                DatasetAssetType.Archive,
                "bundle.zip",
                zip),
            CancellationToken.None);
        Assert.Equal("application/zip", zipResult.ContentType);

        using var jsonl = Utf8("  [{\"text\":\"سلام\"}]\n");
        var jsonlResult = await UploadHandler(context, context.Owner).Handle(
            new UploadDatasetAssetCommand(
                context.Project.Id,
                context.Dataset.Id,
                1,
                DatasetAssetType.CorpusFile,
                "corpus.jsonl",
                jsonl),
            CancellationToken.None);
        Assert.Equal("application/x-ndjson", jsonlResult.ContentType);

        Assert.Equal(2, context.Assets.Assets.Count);
        Assert.Equal(3, context.Version.ContentRevision);
    }

    [Fact]
    public async Task UploadAsset_RejectsInvalidFileNameExtensionContentAndConfiguredLimits()
    {
        var context = new DatasetTestContext();

        await AssertUploadFails(context, DatasetAssetType.Other, "bad.exe", [1, 2, 3]);
        await AssertUploadFails(context, DatasetAssetType.CorpusFile, "file.csv.exe", [1, 2, 3]);
        await AssertUploadFails(context, DatasetAssetType.CorpusFile, "noextension", [1, 2, 3]);
        await AssertUploadFails(context, DatasetAssetType.Archive, "fake.zip", Encoding.UTF8.GetBytes("not a zip"));
        await AssertUploadFails(context, DatasetAssetType.CorpusFile, "bad.txt", [0xFF, 0xFE]);
        await AssertUploadFails(context, DatasetAssetType.CorpusFile, "control.txt", [0x01, 0x41]);
        await AssertUploadFails(context, DatasetAssetType.CorpusFile, "empty.txt", []);
        await AssertUploadFails(context, DatasetAssetType.CorpusFile, "bad.json", Encoding.UTF8.GetBytes("hello"));
        await AssertUploadFails(context, DatasetAssetType.CorpusFile, "bad.zip", Encoding.UTF8.GetBytes("text"));

        using (var limited = Utf8("123456"))
        {
            await Assert.ThrowsAsync<RequestValidationException>(() => UploadHandler(
                context,
                context.Owner,
                new DatasetAssetUploadOptions { MaxFileSizeBytes = 5 }).Handle(
                new UploadDatasetAssetCommand(
                    context.Project.Id,
                    context.Dataset.Id,
                    1,
                    DatasetAssetType.CorpusFile,
                    "data.txt",
                    limited),
                CancellationToken.None));
        }

        using (var narrowed = Utf8("a,b\n"))
        {
            await Assert.ThrowsAsync<RequestValidationException>(() => UploadHandler(
                context,
                context.Owner,
                new DatasetAssetUploadOptions
                {
                    AllowedExtensions = new HashSet<string>([".txt"], StringComparer.OrdinalIgnoreCase)
                }).Handle(
                new UploadDatasetAssetCommand(
                    context.Project.Id,
                    context.Dataset.Id,
                    1,
                    DatasetAssetType.CorpusFile,
                    "data.csv",
                    narrowed),
                CancellationToken.None));
        }

        Assert.Empty(context.Assets.Assets);
        Assert.Empty(context.Storage.Files);
        Assert.Empty(context.Activities.Activities);
        Assert.Equal(1, context.Version.ContentRevision);
        Assert.Equal(0, context.Workflow.ProjectLockCalls);
    }

    [Theory]
    [InlineData(DatasetVersionStatus.Published)]
    [InlineData(DatasetVersionStatus.Discarded)]
    public async Task UploadAsset_RejectsNonDraftVersionsBeforeReadingOrSaving(DatasetVersionStatus status)
    {
        var context = new DatasetTestContext(
            datasetStatus: DatasetStatus.Active,
            versionStatus: status);
        using var content = Utf8("a,b\n");

        await Assert.ThrowsAsync<ConflictException>(() => UploadHandler(context, context.Owner).Handle(
            new UploadDatasetAssetCommand(
                context.Project.Id,
                context.Dataset.Id,
                1,
                DatasetAssetType.CorpusFile,
                "data.csv",
                content),
            CancellationToken.None));

        Assert.Empty(context.Storage.Files);
        Assert.Empty(context.Assets.Assets);
        Assert.Equal(0, context.Workflow.ProjectLockCalls);
    }

    [Fact]
    public async Task UploadAsset_RejectsReadOnlyRolesAndLockedProjectBeforeSaving()
    {
        var context = new DatasetTestContext();
        using var viewerContent = Utf8("a,b\n");
        await Assert.ThrowsAsync<ForbiddenException>(() => UploadHandler(context, context.Viewer).Handle(
            new UploadDatasetAssetCommand(
                context.Project.Id,
                context.Dataset.Id,
                1,
                DatasetAssetType.CorpusFile,
                "data.csv",
                viewerContent),
            CancellationToken.None));

        using var reviewContent = Utf8("a,b\n");
        await Assert.ThrowsAsync<ForbiddenException>(() => UploadHandler(context, context.ReviewerMember).Handle(
            new UploadDatasetAssetCommand(
                context.Project.Id,
                context.Dataset.Id,
                1,
                DatasetAssetType.CorpusFile,
                "data.csv",
                reviewContent),
            CancellationToken.None));

        var locked = new DatasetTestContext(projectStatus: ProjectStatus.UnderReview);
        using var lockedContent = Utf8("a,b\n");
        await Assert.ThrowsAsync<ConflictException>(() => UploadHandler(locked, locked.Owner).Handle(
            new UploadDatasetAssetCommand(
                locked.Project.Id,
                locked.Dataset.Id,
                1,
                DatasetAssetType.CorpusFile,
                "data.csv",
                lockedContent),
            CancellationToken.None));

        Assert.Empty(context.Storage.Files);
        Assert.Empty(locked.Storage.Files);
    }

    [Fact]
    public async Task UploadAsset_StorageFailureCreatesNoRowOrRevision()
    {
        var context = new DatasetTestContext();
        context.Storage.SaveException = new InvalidOperationException("storage failed");
        using var content = Utf8("a,b\n");

        await Assert.ThrowsAsync<InvalidOperationException>(() => UploadHandler(context, context.Owner).Handle(
            new UploadDatasetAssetCommand(
                context.Project.Id,
                context.Dataset.Id,
                1,
                DatasetAssetType.CorpusFile,
                "data.csv",
                content),
            CancellationToken.None));

        Assert.Empty(context.Assets.Assets);
        Assert.Empty(context.Storage.Files);
        Assert.Equal(1, context.Version.ContentRevision);
        Assert.Empty(context.Activities.Activities);
        Assert.Equal(0, context.Workflow.ProjectLockCalls);
    }

    [Fact]
    public async Task UploadAsset_ConcurrentStateChangeAfterSaveCompensatesStoredFile()
    {
        var context = new DatasetTestContext();
        context.Workflow.BeforeProjectLock = () => context.Project.SubmitForReview();
        using var content = Utf8("a,b\n");

        await Assert.ThrowsAsync<ConflictException>(() => UploadHandler(context, context.Owner).Handle(
            new UploadDatasetAssetCommand(
                context.Project.Id,
                context.Dataset.Id,
                1,
                DatasetAssetType.CorpusFile,
                "data.csv",
                content),
            CancellationToken.None));

        Assert.Empty(context.Assets.Assets);
        Assert.Empty(context.Storage.Files);
        Assert.Single(context.Storage.DeletedKeys);
        Assert.Equal(1, context.Version.ContentRevision);
        Assert.Equal(1, context.Workflow.ProjectLockCalls);
    }

    [Fact]
    public async Task UploadAsset_CompensationFailureIsSwallowedAndOriginalErrorIsRethrown()
    {
        var context = new DatasetTestContext();
        context.Workflow.BeforeProjectLock = () => context.Project.SubmitForReview();
        context.Storage.DeleteException = new InvalidOperationException("cleanup failed");
        using var content = Utf8("a,b\n");

        await Assert.ThrowsAsync<ConflictException>(() => UploadHandler(context, context.Owner).Handle(
            new UploadDatasetAssetCommand(
                context.Project.Id,
                context.Dataset.Id,
                1,
                DatasetAssetType.CorpusFile,
                "data.csv",
                content),
            CancellationToken.None));

        Assert.Single(context.Storage.DeletedKeys);
        Assert.Single(context.Storage.Files);
    }

    [Fact]
    public async Task ListAndGetAssets_ReturnMetadataWithoutKeyAndEnforceVisibility()
    {
        var context = new DatasetTestContext();
        var first = context.SeedAsset();
        context.SeedAsset(fileName: "second.csv");

        var page = await ListHandler(context, context.ReviewerMember).Handle(
            new ListDatasetAssetsQuery(context.Project.Id, context.Dataset.Id, 1, Page: 1, PageSize: 1),
            CancellationToken.None);
        Assert.Equal(2, page.TotalCount);
        Assert.Single(page.Items);
        Assert.Null(typeof(DatasetAssetDto).GetProperty("StorageKey"));

        var asset = await GetHandler(context, context.ReviewerMember).Handle(
            new GetDatasetAssetQuery(context.Project.Id, context.Dataset.Id, 1, first.Id),
            CancellationToken.None);
        Assert.Equal(first.Id, asset.Id);
        Assert.Equal(first.StorageProvider, asset.StorageProvider);

        await Assert.ThrowsAsync<ForbiddenException>(() => ListHandler(context, context.Viewer).Handle(
            new ListDatasetAssetsQuery(context.Project.Id, context.Dataset.Id, 1),
            CancellationToken.None));
        await Assert.ThrowsAsync<ForbiddenException>(() => GetHandler(context, context.Viewer).Handle(
            new GetDatasetAssetQuery(context.Project.Id, context.Dataset.Id, 1, first.Id),
            CancellationToken.None));

        var published = new DatasetTestContext(
            datasetStatus: DatasetStatus.Active,
            versionStatus: DatasetVersionStatus.Published);
        var publishedAsset = published.SeedAsset();
        var viewerAsset = await GetHandler(published, published.Viewer).Handle(
            new GetDatasetAssetQuery(published.Project.Id, published.Dataset.Id, 1, publishedAsset.Id),
            CancellationToken.None);
        Assert.Equal(publishedAsset.Id, viewerAsset.Id);
    }

    [Fact]
    public async Task DownloadAsset_ReturnsContentAndEnforcesVisibilityMissingObjectAndDeletedAudit()
    {
        var context = new DatasetTestContext();
        var asset = context.SeedAsset(content: "a,b\n1,2\n");

        var download = await DownloadHandler(context, context.ReviewerMember).Handle(
            new DownloadDatasetAssetQuery(context.Project.Id, context.Dataset.Id, 1, asset.Id),
            CancellationToken.None);
        using (download.Content)
        {
            using var reader = new StreamReader(download.Content);
            Assert.Equal("a,b\n1,2\n", await reader.ReadToEndAsync());
        }
        Assert.Equal(asset.ContentType, download.ContentType);
        Assert.Equal(asset.FileName, download.FileName);
        Assert.Equal(asset.SizeBytes, download.SizeBytes);

        await Assert.ThrowsAsync<ForbiddenException>(() => DownloadHandler(context, context.Viewer).Handle(
            new DownloadDatasetAssetQuery(context.Project.Id, context.Dataset.Id, 1, asset.Id),
            CancellationToken.None));

        context.Dataset.MarkDeleted(context.Clock.UtcNow, context.OwnerId);
        await Assert.ThrowsAsync<ForbiddenException>(() => DownloadHandler(context, context.Owner).Handle(
            new DownloadDatasetAssetQuery(context.Project.Id, context.Dataset.Id, 1, asset.Id, IncludeDeleted: true),
            CancellationToken.None));

        var audit = await DownloadHandler(context, context.Admin).Handle(
            new DownloadDatasetAssetQuery(context.Project.Id, context.Dataset.Id, 1, asset.Id, IncludeDeleted: true),
            CancellationToken.None);
        audit.Content.Dispose();

        var missingContext = new DatasetTestContext();
        var missingAsset = missingContext.SeedAsset();
        missingContext.Storage.Files.Remove(missingAsset.StorageKey);
        var exception = await Assert.ThrowsAsync<NotFoundException>(() =>
            DownloadHandler(missingContext, missingContext.Owner).Handle(
                new DownloadDatasetAssetQuery(
                    missingContext.Project.Id,
                    missingContext.Dataset.Id,
                    1,
                    missingAsset.Id),
                CancellationToken.None));
        Assert.DoesNotContain(missingAsset.StorageKey, exception.Message);

        var published = new DatasetTestContext(
            datasetStatus: DatasetStatus.Active,
            versionStatus: DatasetVersionStatus.Published);
        var publishedAsset = published.SeedAsset();
        var viewerDownload = await DownloadHandler(published, published.Viewer).Handle(
            new DownloadDatasetAssetQuery(
                published.Project.Id,
                published.Dataset.Id,
                1,
                publishedAsset.Id),
            CancellationToken.None);
        viewerDownload.Content.Dispose();
    }

    [Fact]
    public async Task DeleteAsset_RemovesRowIncrementsRevisionRecordsActivityAndDeletesFileAfterCommit()
    {
        var context = new DatasetTestContext();
        var asset = context.SeedAsset();

        await Assert.ThrowsAsync<ForbiddenException>(() => DeleteHandler(context, context.Viewer).Handle(
            new DeleteDatasetAssetCommand(context.Project.Id, context.Dataset.Id, 1, asset.Id),
            CancellationToken.None));

        await DeleteHandler(context, context.Collaborator).Handle(
            new DeleteDatasetAssetCommand(context.Project.Id, context.Dataset.Id, 1, asset.Id),
            CancellationToken.None);

        Assert.Empty(context.Assets.Assets);
        Assert.Empty(context.Storage.Files);
        Assert.Contains(asset.StorageKey, context.Storage.DeletedKeys);
        Assert.Equal(2, context.Version.ContentRevision);
        Assert.Single(context.Activities.Activities, activity =>
            activity.Type == DatasetActivityType.AssetRemoved);

        await Assert.ThrowsAsync<NotFoundException>(() => DeleteHandler(context, context.Owner).Handle(
            new DeleteDatasetAssetCommand(context.Project.Id, context.Dataset.Id, 1, asset.Id),
            CancellationToken.None));
    }

    [Fact]
    public async Task DeleteAsset_DeleteFailureAfterCommitLeavesOrphanAndStillSucceeds()
    {
        var context = new DatasetTestContext();
        var asset = context.SeedAsset();
        context.Storage.DeleteException = new InvalidOperationException("cleanup failed");

        await DeleteHandler(context, context.Owner).Handle(
            new DeleteDatasetAssetCommand(context.Project.Id, context.Dataset.Id, 1, asset.Id),
            CancellationToken.None);

        Assert.Empty(context.Assets.Assets);
        Assert.Single(context.Storage.Files);
        Assert.Contains(asset.StorageKey, context.Storage.DeletedKeys);
        Assert.Equal(2, context.Version.ContentRevision);
    }

    [Fact]
    public async Task DeleteAsset_RejectsPublishedVersionAndDoesNotTouchStorage()
    {
        var context = new DatasetTestContext(
            datasetStatus: DatasetStatus.Active,
            versionStatus: DatasetVersionStatus.Published);
        var asset = context.SeedAsset();

        await Assert.ThrowsAsync<ConflictException>(() => DeleteHandler(context, context.Owner).Handle(
            new DeleteDatasetAssetCommand(context.Project.Id, context.Dataset.Id, 1, asset.Id),
            CancellationToken.None));

        Assert.Single(context.Assets.Assets);
        Assert.Single(context.Storage.Files);
        Assert.Empty(context.Storage.DeletedKeys);
        Assert.Equal(1, context.Version.ContentRevision);
    }

    [Fact]
    public void AssetValidators_RejectInvalidInput()
    {
        using var content = Utf8("a,b\n");
        var validator = new UploadDatasetAssetCommandValidator();

        var badType = validator.Validate(new UploadDatasetAssetCommand(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            1,
            (DatasetAssetType)999,
            "data.csv",
            content));
        Assert.False(badType.IsValid);

        var blankName = validator.Validate(new UploadDatasetAssetCommand(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            1,
            DatasetAssetType.CorpusFile,
            "   ",
            content));
        Assert.False(blankName.IsValid);

        var nullContent = validator.Validate(new UploadDatasetAssetCommand(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            1,
            DatasetAssetType.CorpusFile,
            "data.csv",
            null!));
        Assert.False(nullContent.IsValid);
    }

    private static async Task AssertUploadFails(
        DatasetTestContext context,
        DatasetAssetType assetType,
        string fileName,
        byte[] bytes)
    {
        using var content = new MemoryStream(bytes);

        await Assert.ThrowsAsync<RequestValidationException>(() => UploadHandler(context, context.Owner).Handle(
            new UploadDatasetAssetCommand(
                context.Project.Id,
                context.Dataset.Id,
                1,
                assetType,
                fileName,
                content),
            CancellationToken.None));
    }
}
