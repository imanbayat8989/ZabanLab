using System.Reflection;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.Datasets.Versions.CreateDatasetVersion;
using ZabanLab.Application.Modules.Datasets.Versions.DiscardDatasetVersion;
using ZabanLab.Application.Modules.Datasets.Versions.GetDatasetValidationRun;
using ZabanLab.Application.Modules.Datasets.Versions.GetDatasetVersion;
using ZabanLab.Application.Modules.Datasets.Versions.ListDatasetValidationRuns;
using ZabanLab.Application.Modules.Datasets.Versions.ListDatasetVersions;
using ZabanLab.Application.Modules.Datasets.Versions.PublishDatasetVersion;
using ZabanLab.Application.Modules.Datasets.Versions.UpdateDatasetVersion;
using ZabanLab.Application.Modules.Datasets.Versions.ValidateDatasetVersion;
using ZabanLab.Domain.Common;
using ZabanLab.Domain.Modules.Datasets;
using ZabanLab.Domain.Modules.Projects;
using ZabanLab.UnitTests.TestDoubles;

namespace ZabanLab.UnitTests.Application;

public sealed class DatasetVersionHandlerTests
{
    private static CreateDatasetVersionCommandHandler CreateVersionHandler(
        DatasetTestContext context,
        FakeCurrentUser user) =>
        new(
            context.Datasets,
            context.Versions,
            context.Activities,
            context.Projects,
            context.Members,
            context.Workflow,
            user,
            context.Clock);

    private static UpdateDatasetVersionCommandHandler UpdateVersionHandler(
        DatasetTestContext context,
        FakeCurrentUser user) =>
        new(
            context.Datasets,
            context.Versions,
            context.Activities,
            context.Projects,
            context.Members,
            context.Workflow,
            user,
            context.Clock);

    private static DiscardDatasetVersionCommandHandler DiscardVersionHandler(
        DatasetTestContext context,
        FakeCurrentUser user) =>
        new(
            context.Datasets,
            context.Versions,
            context.Activities,
            context.Projects,
            context.Members,
            context.Workflow,
            user,
            context.Clock);

    private static PublishDatasetVersionCommandHandler PublishVersionHandler(
        DatasetTestContext context,
        FakeCurrentUser user) =>
        new(
            context.Datasets,
            context.Versions,
            context.ValidationRuns,
            context.Activities,
            context.Projects,
            context.Members,
            context.Workflow,
            user,
            context.Clock);

    private static ValidateDatasetVersionCommandHandler ValidateVersionHandler(
        DatasetTestContext context,
        FakeCurrentUser user) =>
        new(
            context.Datasets,
            context.Versions,
            context.Documents,
            context.Assets,
            context.ValidationRuns,
            context.Activities,
            context.Storage,
            context.Projects,
            context.Members,
            context.Workflow,
            user,
            context.Clock);

    private static ListDatasetVersionsQueryHandler ListVersionsHandler(
        DatasetTestContext context,
        FakeCurrentUser user) =>
        new(context.Datasets, context.Versions, context.Projects, context.Members, user);

    private static GetDatasetVersionQueryHandler GetVersionHandler(
        DatasetTestContext context,
        FakeCurrentUser user) =>
        new(context.Datasets, context.Versions, context.Projects, context.Members, user);

    private static ListDatasetValidationRunsQueryHandler ListRunsHandler(
        DatasetTestContext context,
        FakeCurrentUser user) =>
        new(
            context.Datasets,
            context.Versions,
            context.ValidationRuns,
            context.Projects,
            context.Members,
            user);

    private static GetDatasetValidationRunQueryHandler GetRunHandler(
        DatasetTestContext context,
        FakeCurrentUser user) =>
        new(
            context.Datasets,
            context.Versions,
            context.ValidationRuns,
            context.Projects,
            context.Members,
            user);

    [Fact]
    public async Task CreateVersion_CopiesProvenanceFromLatestPublishedButNotDocuments_AndNumbersAreNeverReused()
    {
        var context = new DatasetTestContext(
            datasetStatus: DatasetStatus.Active,
            versionStatus: DatasetVersionStatus.Published);
        context.SeedDocument("doc-1", "Published document text");

        var v2 = await CreateVersionHandler(context, context.Collaborator).Handle(
            new CreateDatasetVersionCommand(context.Project.Id, context.Dataset.Id),
            CancellationToken.None);

        Assert.Equal(2, v2.VersionNumber);
        Assert.Equal("Draft", v2.Status);
        Assert.Equal(1, v2.ContentRevision);
        Assert.Equal("Initial release", v2.Description);
        Assert.Equal("Public posts for research", v2.Source);
        Assert.Equal("CC-BY-4.0", v2.License);
        Assert.Equal("https://example.org/source", v2.SourceUrl);
        Assert.Equal("Example Research Group (2026)", v2.Citation);
        Assert.Equal(0, v2.DocumentCount);
        Assert.Equal(2, context.Dataset.LatestVersionNumber);
        Assert.Contains(context.Documents.Documents, document => document.DatasetVersionId == context.Version.Id);
        Assert.DoesNotContain(context.Documents.Documents, document => document.DatasetVersionId == v2.Id);

        var draft = await context.Versions.GetByNumberAsync(context.Dataset.Id, 2);
        Assert.NotNull(draft);

        await DiscardVersionHandler(context, context.Collaborator).Handle(
            new DiscardDatasetVersionCommand(context.Project.Id, context.Dataset.Id, 2),
            CancellationToken.None);

        var v3 = await CreateVersionHandler(context, context.Collaborator).Handle(
            new CreateDatasetVersionCommand(context.Project.Id, context.Dataset.Id, Citation: "New citation"),
            CancellationToken.None);

        Assert.Equal(3, v3.VersionNumber);
        Assert.Equal("New citation", v3.Citation);
        Assert.Equal(3, context.Dataset.LatestVersionNumber);
        Assert.Equal(3, context.Versions.Versions.Count);
    }

    [Fact]
    public async Task CreateVersion_RejectsSecondDraftViewerAndReadOnlyDataset()
    {
        var context = new DatasetTestContext(
            datasetStatus: DatasetStatus.Active,
            versionStatus: DatasetVersionStatus.Published);
        await CreateVersionHandler(context, context.Owner).Handle(
            new CreateDatasetVersionCommand(context.Project.Id, context.Dataset.Id),
            CancellationToken.None);

        await Assert.ThrowsAsync<ConflictException>(() => CreateVersionHandler(context, context.Owner).Handle(
            new CreateDatasetVersionCommand(context.Project.Id, context.Dataset.Id),
            CancellationToken.None));

        var activeNoDraft = new DatasetTestContext(
            datasetStatus: DatasetStatus.Active,
            versionStatus: DatasetVersionStatus.Published);
        await Assert.ThrowsAsync<ForbiddenException>(() => CreateVersionHandler(activeNoDraft, activeNoDraft.Viewer).Handle(
            new CreateDatasetVersionCommand(activeNoDraft.Project.Id, activeNoDraft.Dataset.Id),
            CancellationToken.None));

        var deprecated = new DatasetTestContext(
            datasetStatus: DatasetStatus.Deprecated,
            versionStatus: DatasetVersionStatus.Discarded);
        await Assert.ThrowsAsync<ConflictException>(() => CreateVersionHandler(deprecated, deprecated.Owner).Handle(
            new CreateDatasetVersionCommand(deprecated.Project.Id, deprecated.Dataset.Id),
            CancellationToken.None));
        Assert.Equal(1, deprecated.Dataset.LatestVersionNumber);
    }

    [Fact]
    public async Task CreateVersion_InvalidSourceUrlDoesNotConsumeVersionNumber()
    {
        var context = new DatasetTestContext(
            datasetStatus: DatasetStatus.Active,
            versionStatus: DatasetVersionStatus.Published);

        await Assert.ThrowsAsync<DomainValidationException>(() => CreateVersionHandler(context, context.Owner).Handle(
            new CreateDatasetVersionCommand(context.Project.Id, context.Dataset.Id, SourceUrl: "ftp://bad"),
            CancellationToken.None));

        Assert.Equal(1, context.Dataset.LatestVersionNumber);
        Assert.Single(context.Versions.Versions);
    }

    [Fact]
    public async Task UpdateVersionMetadata_ChangedValueIncrementsRevisionOnceAndIdenticalUpdateDoesNothing()
    {
        var context = new DatasetTestContext();
        var originalRevision = context.Version.ContentRevision;

        var changed = await UpdateVersionHandler(context, context.Collaborator).Handle(
            new UpdateDatasetVersionCommand(
                context.Project.Id,
                context.Dataset.Id,
                context.Version.VersionNumber,
                "  New notes  ",
                "Public posts for research",
                "CC-BY-4.0",
                "https://example.org/source",
                "Example Research Group (2026)"),
            CancellationToken.None);

        Assert.Equal("New notes", changed.Description);
        Assert.Equal(originalRevision + 1, changed.ContentRevision);
        Assert.Single(context.Activities.Activities, activity =>
            activity.Type == DatasetActivityType.VersionMetadataUpdated);

        var identical = await UpdateVersionHandler(context, context.Collaborator).Handle(
            new UpdateDatasetVersionCommand(
                context.Project.Id,
                context.Dataset.Id,
                context.Version.VersionNumber,
                "New notes",
                "Public posts for research",
                "CC-BY-4.0",
                "https://example.org/source",
                "Example Research Group (2026)"),
            CancellationToken.None);

        Assert.Equal(originalRevision + 1, identical.ContentRevision);
        Assert.Single(context.Activities.Activities, activity =>
            activity.Type == DatasetActivityType.VersionMetadataUpdated);
    }

    [Fact]
    public async Task UpdateVersionMetadata_RejectsPublishedAndReadOnlyRoles()
    {
        var published = new DatasetTestContext(
            datasetStatus: DatasetStatus.Active,
            versionStatus: DatasetVersionStatus.Published);

        await Assert.ThrowsAsync<ConflictException>(() => UpdateVersionHandler(published, published.Owner).Handle(
            new UpdateDatasetVersionCommand(
                published.Project.Id,
                published.Dataset.Id,
                published.Version.VersionNumber,
                "Changed",
                null,
                null,
                null,
                null),
            CancellationToken.None));

        var draft = new DatasetTestContext();
        await Assert.ThrowsAsync<ForbiddenException>(() => UpdateVersionHandler(draft, draft.Viewer).Handle(
            new UpdateDatasetVersionCommand(
                draft.Project.Id,
                draft.Dataset.Id,
                draft.Version.VersionNumber,
                "Changed",
                null,
                null,
                null,
                null),
            CancellationToken.None));
        await Assert.ThrowsAsync<ForbiddenException>(() => UpdateVersionHandler(draft, draft.ReviewerMember).Handle(
            new UpdateDatasetVersionCommand(
                draft.Project.Id,
                draft.Dataset.Id,
                draft.Version.VersionNumber,
                "Changed",
                null,
                null,
                null,
                null),
            CancellationToken.None));
    }

    [Fact]
    public async Task DiscardVersion_FreezesContentAndKeepsRevision()
    {
        var context = new DatasetTestContext();
        context.Version.RegisterContentChange();
        var revision = context.Version.ContentRevision;

        var discarded = await DiscardVersionHandler(context, context.Collaborator).Handle(
            new DiscardDatasetVersionCommand(context.Project.Id, context.Dataset.Id, context.Version.VersionNumber),
            CancellationToken.None);

        Assert.Equal("Discarded", discarded.Status);
        Assert.Equal(revision, discarded.ContentRevision);
        Assert.Equal(context.Clock.UtcNow, context.Version.DiscardedAtUtc);
        Assert.Single(context.Activities.Activities, activity =>
            activity.Type == DatasetActivityType.VersionDiscarded);

        await Assert.ThrowsAsync<ConflictException>(() => DiscardVersionHandler(context, context.Owner).Handle(
            new DiscardDatasetVersionCommand(context.Project.Id, context.Dataset.Id, context.Version.VersionNumber),
            CancellationToken.None));

        Assert.Throws<DomainException>(() => context.Version.RegisterContentChange());
    }

    [Fact]
    public async Task ValidateVersion_NoDocumentsFailsWithStableCodeAndRevisionsStayUnchanged()
    {
        var context = new DatasetTestContext();

        var run = await ValidateVersionHandler(context, context.Collaborator).Handle(
            new ValidateDatasetVersionCommand(context.Project.Id, context.Dataset.Id, context.Version.VersionNumber),
            CancellationToken.None);

        Assert.Equal(1, run.RunNumber);
        Assert.Equal("Failed", run.Status);
        Assert.Equal(1, run.ContentRevision);
        Assert.Equal(1, run.ErrorCount);
        Assert.Contains(run.Issues, issue =>
            issue.Code == DatasetValidationCodes.DocumentsEmpty &&
            issue.Severity == nameof(ValidationSeverity.Error));
        Assert.Equal(1, context.Version.ContentRevision);
        Assert.Single(context.Activities.Activities, activity =>
            activity.Type == DatasetActivityType.ValidationFailed);
        Assert.Single(context.ValidationRuns.Runs);
    }

    [Fact]
    public async Task ValidateVersion_ValidCorpusPassesAndDuplicateTextIsWarningOnly()
    {
        var context = new DatasetTestContext();
        context.SeedDocument("doc-1", "سلام دنیا");
        context.SeedDocument("doc-2", "سلام دنیا");

        var run = await ValidateVersionHandler(context, context.Owner).Handle(
            new ValidateDatasetVersionCommand(context.Project.Id, context.Dataset.Id, context.Version.VersionNumber),
            CancellationToken.None);

        Assert.Equal("Passed", run.Status);
        Assert.Equal(0, run.ErrorCount);
        Assert.Equal(2, run.WarningCount);
        Assert.Equal(2, run.DocumentCount);
        Assert.Equal(2, run.Issues.Count(issue =>
            issue.Code == DatasetValidationCodes.DocumentDuplicateText &&
            issue.Severity == nameof(ValidationSeverity.Warning)));
        Assert.Single(context.Activities.Activities, activity =>
            activity.Type == DatasetActivityType.ValidationPassed);
    }

    [Fact]
    public async Task ValidateVersion_ReportsMissingMetadataAndCitationWarning()
    {
        var context = new DatasetTestContext();
        context.Version.UpdateMetadata(null, null, null, null, null);
        context.SeedDocument("doc-1", "متن یکتا");

        var run = await ValidateVersionHandler(context, context.Owner).Handle(
            new ValidateDatasetVersionCommand(context.Project.Id, context.Dataset.Id, context.Version.VersionNumber),
            CancellationToken.None);

        Assert.Equal("Failed", run.Status);
        Assert.Contains(run.Issues, issue => issue.Code == DatasetValidationCodes.MetadataSourceMissing);
        Assert.Contains(run.Issues, issue => issue.Code == DatasetValidationCodes.MetadataLicenseMissing);
        Assert.Contains(run.Issues, issue =>
            issue.Code == DatasetValidationCodes.MetadataCitationMissing &&
            issue.Severity == nameof(ValidationSeverity.Warning));
    }

    [Fact]
    public async Task ValidateVersion_ReportsDocumentIntegrityAndControlCharacterErrors()
    {
        var context = new DatasetTestContext();
        var document = DatasetDocument.Create(context.Version.Id, "abc", "doc-1");
        var controlDocument = DatasetDocument.Create(context.Version.Id, "bad\u0001text", "doc-2");
        await context.Documents.AddRangeAsync([document, controlDocument]);

        typeof(DatasetDocument).GetProperty(nameof(DatasetDocument.CharacterCount))!.SetValue(document, 99);

        var run = await ValidateVersionHandler(context, context.Owner).Handle(
            new ValidateDatasetVersionCommand(context.Project.Id, context.Dataset.Id, context.Version.VersionNumber),
            CancellationToken.None);

        Assert.Equal("Failed", run.Status);
        Assert.Contains(run.Issues, issue =>
            issue.Code == DatasetValidationCodes.DocumentIntegrityMismatch &&
            issue.DocumentId == document.Id);
        Assert.Contains(run.Issues, issue =>
            issue.Code == DatasetValidationCodes.DocumentControlCharacter &&
            issue.DocumentId == controlDocument.Id);
    }

    [Fact]
    public async Task ValidateVersion_ReportsAssetStorageSizeAndHashErrors()
    {
        var context = new DatasetTestContext();
        context.SeedDocument("doc-1", "unique document");
        var missingAsset = context.SeedAsset();
        var wrongSizeAsset = context.SeedAsset();
        var wrongHashAsset = context.SeedAsset();

        context.Storage.Files.Remove(missingAsset.StorageKey);
        context.Storage.InfoOverrides[wrongSizeAsset.StorageKey] = new FileStorageInfo(
            wrongSizeAsset.SizeBytes + 1,
            wrongSizeAsset.ContentType,
            null);
        context.Storage.InfoOverrides[wrongHashAsset.StorageKey] = new FileStorageInfo(
            wrongHashAsset.SizeBytes,
            wrongHashAsset.ContentType,
            new string('0', 64));

        var run = await ValidateVersionHandler(context, context.Owner).Handle(
            new ValidateDatasetVersionCommand(context.Project.Id, context.Dataset.Id, context.Version.VersionNumber),
            CancellationToken.None);

        Assert.Equal("Failed", run.Status);
        Assert.Equal(3, run.AssetCount);
        Assert.Contains(run.Issues, issue =>
            issue.Code == DatasetValidationCodes.AssetStorageMissing &&
            issue.AssetId == missingAsset.Id);
        Assert.Contains(run.Issues, issue =>
            issue.Code == DatasetValidationCodes.AssetSizeMismatch &&
            issue.AssetId == wrongSizeAsset.Id);
        Assert.Contains(run.Issues, issue =>
            issue.Code == DatasetValidationCodes.AssetHashMismatch &&
            issue.AssetId == wrongHashAsset.Id);
    }

    [Fact]
    public async Task ValidateVersion_MoreThanFiveHundredIssuesSetsTruncatedAndKeepsActualCounts()
    {
        var context = new DatasetTestContext();
        var documents = Enumerable.Range(0, 501)
            .Select(index => DatasetDocument.Create(context.Version.Id, "same text", $"id-{index}"))
            .ToArray();
        await context.Documents.AddRangeAsync(documents);

        var run = await ValidateVersionHandler(context, context.Owner).Handle(
            new ValidateDatasetVersionCommand(context.Project.Id, context.Dataset.Id, context.Version.VersionNumber),
            CancellationToken.None);

        Assert.Equal("Passed", run.Status);
        Assert.Equal(0, run.ErrorCount);
        Assert.Equal(501, run.WarningCount);
        Assert.True(run.IsTruncated);
        Assert.Equal(DatasetValidationRun.StoredIssueLimit, run.Issues.Count);
        var stored = await context.ValidationRuns.ListIssuesAsync(run.Id);
        Assert.Equal(DatasetValidationRun.StoredIssueLimit, stored.Count);
    }

    [Fact]
    public async Task PublishVersion_FailsWithoutPassingCurrentValidationOrDocuments()
    {
        var context = new DatasetTestContext();

        await Assert.ThrowsAsync<ConflictException>(() => PublishVersionHandler(context, context.Owner).Handle(
            new PublishDatasetVersionCommand(context.Project.Id, context.Dataset.Id, context.Version.VersionNumber),
            CancellationToken.None));

        var failed = await ValidateVersionHandler(context, context.Owner).Handle(
            new ValidateDatasetVersionCommand(context.Project.Id, context.Dataset.Id, context.Version.VersionNumber),
            CancellationToken.None);
        Assert.Equal("Failed", failed.Status);

        await Assert.ThrowsAsync<ConflictException>(() => PublishVersionHandler(context, context.Owner).Handle(
            new PublishDatasetVersionCommand(context.Project.Id, context.Dataset.Id, context.Version.VersionNumber),
            CancellationToken.None));

        var noDocRun = DatasetValidationRun.Create(
            context.Version.Id,
            2,
            context.Version.ContentRevision,
            0,
            0,
            0,
            0,
            0,
            context.Clock.UtcNow,
            context.OwnerId);
        await context.ValidationRuns.AddAsync(noDocRun, []);

        await Assert.ThrowsAsync<ConflictException>(() => PublishVersionHandler(context, context.Owner).Handle(
            new PublishDatasetVersionCommand(context.Project.Id, context.Dataset.Id, context.Version.VersionNumber),
            CancellationToken.None));
    }

    [Fact]
    public async Task PublishVersion_StaleValidationAfterContentChangeIsRejected()
    {
        var context = new DatasetTestContext();
        context.SeedDocument("doc-1", "unique text");
        var run = await ValidateVersionHandler(context, context.Owner).Handle(
            new ValidateDatasetVersionCommand(context.Project.Id, context.Dataset.Id, context.Version.VersionNumber),
            CancellationToken.None);
        Assert.Equal("Passed", run.Status);

        context.Version.RegisterContentChange();

        await Assert.ThrowsAsync<ConflictException>(() => PublishVersionHandler(context, context.Owner).Handle(
            new PublishDatasetVersionCommand(context.Project.Id, context.Dataset.Id, context.Version.VersionNumber),
            CancellationToken.None));
        Assert.Equal(DatasetVersionStatus.Draft, context.Version.Status);
    }

    [Fact]
    public async Task PublishVersion_FirstPublishActivatesDatasetAndKeepsValidatedRevision()
    {
        var context = new DatasetTestContext();
        context.SeedDocument("doc-1", "متن یک");
        var validation = await ValidateVersionHandler(context, context.Owner).Handle(
            new ValidateDatasetVersionCommand(context.Project.Id, context.Dataset.Id, context.Version.VersionNumber),
            CancellationToken.None);
        Assert.Equal("Passed", validation.Status);
        var revision = context.Version.ContentRevision;

        var published = await PublishVersionHandler(context, context.Owner).Handle(
            new PublishDatasetVersionCommand(context.Project.Id, context.Dataset.Id, context.Version.VersionNumber),
            CancellationToken.None);

        Assert.Equal("Published", published.Status);
        Assert.Equal(revision, published.ContentRevision);
        Assert.Equal(1, published.DocumentCount);
        Assert.Equal(context.Clock.UtcNow, published.PublishedAtUtc);
        Assert.Equal(context.OwnerId, published.PublishedByUserId);
        Assert.Equal(DatasetStatus.Active, context.Dataset.Status);
        Assert.Contains(context.Activities.Activities, activity =>
            activity.Type == DatasetActivityType.VersionPublished);
        Assert.Contains(context.Activities.Activities, activity =>
            activity.Type == DatasetActivityType.DatasetStatusChanged);
        Assert.True(context.Workflow.ProjectLockCalls > 0);
    }

    [Fact]
    public async Task PublishVersion_LaterPublishKeepsDatasetActiveAndSkipsStatusActivity()
    {
        var context = new DatasetTestContext(
            datasetStatus: DatasetStatus.Active,
            versionStatus: DatasetVersionStatus.Published);
        context.SeedDocument("doc-1", "Published text");

        var v2 = await CreateVersionHandler(context, context.Owner).Handle(
            new CreateDatasetVersionCommand(context.Project.Id, context.Dataset.Id),
            CancellationToken.None);
        await context.Documents.AddRangeAsync(
        [
            DatasetDocument.Create(v2.Id, "Version two document", "doc-v2")
        ]);

        var validation = await ValidateVersionHandler(context, context.Owner).Handle(
            new ValidateDatasetVersionCommand(context.Project.Id, context.Dataset.Id, 2),
            CancellationToken.None);
        Assert.Equal("Passed", validation.Status);

        var published = await PublishVersionHandler(context, context.Owner).Handle(
            new PublishDatasetVersionCommand(context.Project.Id, context.Dataset.Id, 2),
            CancellationToken.None);

        Assert.Equal("Published", published.Status);
        Assert.Equal(2, published.VersionNumber);
        Assert.Equal(DatasetStatus.Active, context.Dataset.Status);
        Assert.DoesNotContain(context.Activities.Activities, activity =>
            activity.Type == DatasetActivityType.DatasetStatusChanged);
        Assert.Contains(context.Activities.Activities, activity =>
            activity.Type == DatasetActivityType.VersionPublished);
    }

    [Fact]
    public async Task PublishVersion_OnlyOwnerOrAdminCanPublish()
    {
        var context = new DatasetTestContext();
        context.SeedDocument("doc-1", "unique text");
        await ValidateVersionHandler(context, context.Owner).Handle(
            new ValidateDatasetVersionCommand(context.Project.Id, context.Dataset.Id, context.Version.VersionNumber),
            CancellationToken.None);

        await Assert.ThrowsAsync<ForbiddenException>(() => PublishVersionHandler(context, context.Collaborator).Handle(
            new PublishDatasetVersionCommand(context.Project.Id, context.Dataset.Id, context.Version.VersionNumber),
            CancellationToken.None));
        await Assert.ThrowsAsync<ForbiddenException>(() => PublishVersionHandler(context, context.Viewer).Handle(
            new PublishDatasetVersionCommand(context.Project.Id, context.Dataset.Id, context.Version.VersionNumber),
            CancellationToken.None));
    }

    [Fact]
    public async Task VersionReads_EnforceViewerPublishedOnlyVisibilityAndAdminDeletedAudit()
    {
        var context = new DatasetTestContext();
        context.SeedDocument("doc-1", "unique text");
        await ValidateVersionHandler(context, context.Owner).Handle(
            new ValidateDatasetVersionCommand(context.Project.Id, context.Dataset.Id, context.Version.VersionNumber),
            CancellationToken.None);

        await Assert.ThrowsAsync<ForbiddenException>(() => GetVersionHandler(context, context.Viewer).Handle(
            new GetDatasetVersionQuery(context.Project.Id, context.Dataset.Id, 1),
            CancellationToken.None));

        var viewerList = await ListVersionsHandler(context, context.Viewer).Handle(
            new ListDatasetVersionsQuery(context.Project.Id, context.Dataset.Id),
            CancellationToken.None);
        Assert.Empty(viewerList.Items);

        var reviewerVersion = await GetVersionHandler(context, context.ReviewerMember).Handle(
            new GetDatasetVersionQuery(context.Project.Id, context.Dataset.Id, 1),
            CancellationToken.None);
        Assert.Equal(1, reviewerVersion.VersionNumber);

        var ownerRuns = await ListRunsHandler(context, context.Owner).Handle(
            new ListDatasetValidationRunsQuery(context.Project.Id, context.Dataset.Id, 1),
            CancellationToken.None);
        var runSummary = Assert.Single(ownerRuns.Items);
        Assert.Equal("Passed", runSummary.Status);

        await Assert.ThrowsAsync<ForbiddenException>(() => ListRunsHandler(context, context.Viewer).Handle(
            new ListDatasetValidationRunsQuery(context.Project.Id, context.Dataset.Id, 1),
            CancellationToken.None));

        await PublishVersionHandler(context, context.Owner).Handle(
            new PublishDatasetVersionCommand(context.Project.Id, context.Dataset.Id, 1),
            CancellationToken.None);

        var viewerVersion = await GetVersionHandler(context, context.Viewer).Handle(
            new GetDatasetVersionQuery(context.Project.Id, context.Dataset.Id, 1),
            CancellationToken.None);
        Assert.Equal("Published", viewerVersion.Status);

        var viewerRuns = await ListRunsHandler(context, context.Viewer).Handle(
            new ListDatasetValidationRunsQuery(context.Project.Id, context.Dataset.Id, 1),
            CancellationToken.None);
        Assert.Single(viewerRuns.Items);

        var runDetail = await GetRunHandler(context, context.Viewer).Handle(
            new GetDatasetValidationRunQuery(context.Project.Id, context.Dataset.Id, 1, runSummary.Id),
            CancellationToken.None);
        Assert.Equal(runSummary.Id, runDetail.Id);
        Assert.Empty(runDetail.Issues);

        context.Dataset.MarkDeleted(context.Clock.UtcNow, context.OwnerId);
        await Assert.ThrowsAsync<NotFoundException>(() => GetVersionHandler(context, context.Admin).Handle(
            new GetDatasetVersionQuery(context.Project.Id, context.Dataset.Id, 1),
            CancellationToken.None));
        await Assert.ThrowsAsync<ForbiddenException>(() => GetVersionHandler(context, context.Owner).Handle(
            new GetDatasetVersionQuery(context.Project.Id, context.Dataset.Id, 1, IncludeDeleted: true),
            CancellationToken.None));
        var audit = await GetVersionHandler(context, context.Admin).Handle(
            new GetDatasetVersionQuery(context.Project.Id, context.Dataset.Id, 1, IncludeDeleted: true),
            CancellationToken.None);
        Assert.Equal("Published", audit.Status);
    }

    [Fact]
    public async Task VersionStateRestrictions_RejectPublishedValidationAndDiscard()
    {
        var context = new DatasetTestContext(
            datasetStatus: DatasetStatus.Active,
            versionStatus: DatasetVersionStatus.Published);

        await Assert.ThrowsAsync<ConflictException>(() => ValidateVersionHandler(context, context.Owner).Handle(
            new ValidateDatasetVersionCommand(context.Project.Id, context.Dataset.Id, 1),
            CancellationToken.None));
        await Assert.ThrowsAsync<ConflictException>(() => DiscardVersionHandler(context, context.Owner).Handle(
            new DiscardDatasetVersionCommand(context.Project.Id, context.Dataset.Id, 1),
            CancellationToken.None));
        await Assert.ThrowsAsync<ConflictException>(() => PublishVersionHandler(context, context.Owner).Handle(
            new PublishDatasetVersionCommand(context.Project.Id, context.Dataset.Id, 1),
            CancellationToken.None));
    }
}
