using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Modules.Datasets.Activity.GetDatasetActivity;
using ZabanLab.Application.Modules.Datasets.Audit.ListDeletedDatasets;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.Datasets.Datasets.ArchiveDataset;
using ZabanLab.Application.Modules.Datasets.Datasets.CreateDataset;
using ZabanLab.Application.Modules.Datasets.Datasets.DeleteDataset;
using ZabanLab.Application.Modules.Datasets.Datasets.DeprecateDataset;
using ZabanLab.Application.Modules.Datasets.Datasets.GetDataset;
using ZabanLab.Application.Modules.Datasets.Datasets.ListDatasets;
using ZabanLab.Application.Modules.Datasets.Datasets.UpdateDataset;
using ZabanLab.Domain.Common;
using ZabanLab.Domain.Modules.Datasets;
using ZabanLab.Domain.Modules.Projects;
using ZabanLab.UnitTests.TestDoubles;

namespace ZabanLab.UnitTests.Application;

public sealed class DatasetHandlerTests
{
    private static CreateDatasetCommandHandler CreateHandler(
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

    private static ListDatasetsQueryHandler ListHandler(
        DatasetTestContext context,
        FakeCurrentUser user) =>
        new(context.Datasets, context.Versions, context.Projects, context.Members, user);

    private static GetDatasetQueryHandler GetHandler(
        DatasetTestContext context,
        FakeCurrentUser user) =>
        new(context.Datasets, context.Versions, context.Projects, context.Members, user);

    private static UpdateDatasetCommandHandler UpdateHandler(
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

    private static DeprecateDatasetCommandHandler DeprecateHandler(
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

    private static ArchiveDatasetCommandHandler ArchiveHandler(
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

    private static DeleteDatasetCommandHandler DeleteHandler(
        DatasetTestContext context,
        FakeCurrentUser user) =>
        new(
            context.Datasets,
            context.Activities,
            context.Projects,
            context.Members,
            context.Workflow,
            user,
            context.Clock);

    private static GetDatasetActivityQueryHandler ActivityHandler(
        DatasetTestContext context,
        FakeCurrentUser user) =>
        new(context.Datasets, context.Activities, context.Projects, context.Members, user);

    [Fact]
    public async Task CreateDataset_CreatesVersionOneAndActivitiesUnderProjectLock()
    {
        var context = new DatasetTestContext(seedDataset: false);
        var handler = CreateHandler(context, context.Owner);

        var result = await handler.Handle(
            new CreateDatasetCommand(context.Project.Id, "  Persian Tweets  ", "  Toxicity corpus  ", "FA-IR"),
            CancellationToken.None);

        Assert.Equal("Persian Tweets", result.Name);
        Assert.Equal("Toxicity corpus", result.Description);
        Assert.Equal("fa-ir", result.LanguageCode);
        Assert.Equal("Draft", result.Status);
        Assert.Equal(1, result.LatestVersionNumber);
        Assert.Equal(1, result.DraftVersionNumber);
        Assert.Null(result.LatestPublishedVersionNumber);

        var dataset = Assert.Single(context.Datasets.Datasets);
        Assert.Equal("Persian Tweets", dataset.Name);

        var version = Assert.Single(context.Versions.Versions);
        Assert.Equal(1, version.VersionNumber);
        Assert.Equal(DatasetVersionStatus.Draft, version.Status);
        Assert.Equal(1, version.ContentRevision);
        Assert.Equal(version.Id, version.Id);

        Assert.Contains(context.Activities.Activities, activity =>
            activity.Type == DatasetActivityType.DatasetCreated);
        Assert.Contains(context.Activities.Activities, activity =>
            activity.Type == DatasetActivityType.VersionCreated);
        Assert.Equal(1, context.Workflow.ProjectLockCalls);
    }

    [Fact]
    public async Task CreateDataset_AllowsAdminWithoutMembershipButDeniesViewerReviewerAndOutsider()
    {
        var context = new DatasetTestContext(seedDataset: false);

        var adminResult = await CreateHandler(context, context.Admin).Handle(
            new CreateDatasetCommand(context.Project.Id, "Admin dataset", null, "fa"),
            CancellationToken.None);
        Assert.Equal("Admin dataset", adminResult.Name);

        await Assert.ThrowsAsync<ForbiddenException>(() => CreateHandler(context, context.Viewer).Handle(
            new CreateDatasetCommand(context.Project.Id, "Viewer dataset", null, "fa"),
            CancellationToken.None));

        await Assert.ThrowsAsync<ForbiddenException>(() => CreateHandler(context, context.ReviewerMember).Handle(
            new CreateDatasetCommand(context.Project.Id, "Reviewer dataset", null, "fa"),
            CancellationToken.None));

        await Assert.ThrowsAsync<ForbiddenException>(() => CreateHandler(context, context.OutsiderReviewer).Handle(
            new CreateDatasetCommand(context.Project.Id, "Outsider dataset", null, "fa"),
            CancellationToken.None));

        Assert.Single(context.Datasets.Datasets);
    }

    [Fact]
    public async Task CreateDataset_DuplicateLiveNameConflictsAndSoftDeletedNameCanBeReused()
    {
        var context = new DatasetTestContext();
        context.Dataset.MarkDeleted(context.Clock.UtcNow, context.OwnerId);

        var result = await CreateHandler(context, context.Owner).Handle(
            new CreateDatasetCommand(context.Project.Id, context.Dataset.Name, null, "fa"),
            CancellationToken.None);

        Assert.Equal(context.Dataset.Name, result.Name);
        Assert.Equal(2, context.Datasets.Datasets.Count);

        await Assert.ThrowsAsync<ConflictException>(() => CreateHandler(context, context.Owner).Handle(
            new CreateDatasetCommand(context.Project.Id, context.Dataset.Name, null, "fa"),
            CancellationToken.None));
    }

    [Theory]
    [InlineData(ProjectStatus.UnderReview)]
    [InlineData(ProjectStatus.Approved)]
    [InlineData(ProjectStatus.Archived)]
    public async Task WriteUseCases_RejectProjectStatusThatDoesNotAllowDatasetEdits(ProjectStatus projectStatus)
    {
        var context = new DatasetTestContext(projectStatus: projectStatus);

        await Assert.ThrowsAsync<ConflictException>(() => UpdateHandler(context, context.Owner).Handle(
            new UpdateDatasetCommand(context.Project.Id, context.Dataset.Id, "Changed", null, "fa"),
            CancellationToken.None));

        await Assert.ThrowsAsync<ConflictException>(() => DeleteHandler(context, context.Owner).Handle(
            new DeleteDatasetCommand(context.Project.Id, context.Dataset.Id),
            CancellationToken.None));

        await Assert.ThrowsAsync<ConflictException>(() => CreateHandler(context, context.Owner).Handle(
            new CreateDatasetCommand(context.Project.Id, "Locked dataset", null, "fa"),
            CancellationToken.None));

        var read = await GetHandler(context, context.Owner).Handle(
            new GetDatasetQuery(context.Project.Id, context.Dataset.Id),
            CancellationToken.None);
        Assert.Equal(context.Dataset.Id, read.Id);
    }

    [Fact]
    public async Task ChangesRequestedProject_AllowsDatasetWrites()
    {
        var context = new DatasetTestContext(projectStatus: ProjectStatus.ChangesRequested);

        var updated = await UpdateHandler(context, context.Collaborator).Handle(
            new UpdateDatasetCommand(context.Project.Id, context.Dataset.Id, "Revised", null, "fa"),
            CancellationToken.None);

        Assert.Equal("Revised", updated.Name);
    }

    [Fact]
    public async Task ListDatasets_SupportsFilterSearchPagingAndReadRoles()
    {
        var context = new DatasetTestContext();
        var second = Dataset.Create(context.Project.Id, "Second corpus", "Another dataset", "fa");
        await context.Datasets.AddAsync(second);

        var page = await ListHandler(context, context.Viewer).Handle(
            new ListDatasetsQuery(
                context.Project.Id,
                Page: 1,
                PageSize: 1,
                Status: "Draft",
                Search: "persian",
                SortBy: "name",
                SortDirection: "asc"),
            CancellationToken.None);

        Assert.Equal(1, page.TotalCount);
        Assert.Single(page.Items);
        Assert.Equal(context.Dataset.Id, page.Items[0].Id);

        var filtered = await ListHandler(context, context.ReviewerMember).Handle(
            new ListDatasetsQuery(context.Project.Id, Status: "Draft", SortBy: "name"),
            CancellationToken.None);
        Assert.Equal(2, filtered.TotalCount);

        await Assert.ThrowsAsync<ForbiddenException>(() => ListHandler(context, context.OutsiderReviewer).Handle(
            new ListDatasetsQuery(context.Project.Id),
            CancellationToken.None));

        await Assert.ThrowsAsync<ForbiddenException>(() => ListHandler(context, context.Owner).Handle(
            new ListDatasetsQuery(context.Project.Id, IncludeDeleted: true),
            CancellationToken.None));
    }

    [Fact]
    public async Task ListDatasets_InvalidStatus_ThrowsValidationError()
    {
        var context = new DatasetTestContext();

        await Assert.ThrowsAsync<RequestValidationException>(() => ListHandler(context, context.Owner).Handle(
            new ListDatasetsQuery(context.Project.Id, Status: "Unknown"),
            CancellationToken.None));
    }

    [Fact]
    public async Task UpdateDataset_UpdatesMetadataAndRecordsActivityOnlyForRealChanges()
    {
        var context = new DatasetTestContext();

        var result = await UpdateHandler(context, context.Collaborator).Handle(
            new UpdateDatasetCommand(context.Project.Id, context.Dataset.Id, "  Renamed  ", "  Notes  ", " FA "),
            CancellationToken.None);

        Assert.Equal("Renamed", result.Name);
        Assert.Equal("Notes", result.Description);
        Assert.Equal("fa", result.LanguageCode);
        Assert.Single(context.Activities.Activities, activity =>
            activity.Type == DatasetActivityType.DatasetUpdated);

        var unchanged = await UpdateHandler(context, context.Collaborator).Handle(
            new UpdateDatasetCommand(context.Project.Id, context.Dataset.Id, "Renamed", "Notes", "fa"),
            CancellationToken.None);

        Assert.Equal("Renamed", unchanged.Name);
        Assert.Single(context.Activities.Activities, activity =>
            activity.Type == DatasetActivityType.DatasetUpdated);
    }

    [Fact]
    public async Task UpdateDataset_RejectsDuplicateNameAndReadOnlyRoles()
    {
        var context = new DatasetTestContext();
        var other = Dataset.Create(context.Project.Id, "Other corpus", null, "fa");
        await context.Datasets.AddAsync(other);

        await Assert.ThrowsAsync<ConflictException>(() => UpdateHandler(context, context.Owner).Handle(
            new UpdateDatasetCommand(context.Project.Id, context.Dataset.Id, "Other corpus", null, "fa"),
            CancellationToken.None));
        Assert.Equal("Persian Corpus", context.Dataset.Name);

        await Assert.ThrowsAsync<ForbiddenException>(() => UpdateHandler(context, context.Viewer).Handle(
            new UpdateDatasetCommand(context.Project.Id, context.Dataset.Id, "Viewer edit", null, "fa"),
            CancellationToken.None));

        await Assert.ThrowsAsync<ForbiddenException>(() => UpdateHandler(context, context.ReviewerMember).Handle(
            new UpdateDatasetCommand(context.Project.Id, context.Dataset.Id, "Reviewer edit", null, "fa"),
            CancellationToken.None));

        await Assert.ThrowsAsync<ForbiddenException>(() => UpdateHandler(context, context.OutsiderReviewer).Handle(
            new UpdateDatasetCommand(context.Project.Id, context.Dataset.Id, "Outsider edit", null, "fa"),
            CancellationToken.None));

        var deprecated = new DatasetTestContext(
            datasetStatus: DatasetStatus.Deprecated,
            versionStatus: DatasetVersionStatus.Discarded);
        await Assert.ThrowsAsync<ConflictException>(() => UpdateHandler(deprecated, deprecated.Owner).Handle(
            new UpdateDatasetCommand(deprecated.Project.Id, deprecated.Dataset.Id, "Deprecated edit", null, "fa"),
            CancellationToken.None));
    }

    [Fact]
    public async Task DeprecateDataset_RequiresActiveDatasetWithNoDraftAndOwnerOrAdmin()
    {
        var active = new DatasetTestContext(
            datasetStatus: DatasetStatus.Active,
            versionStatus: DatasetVersionStatus.Discarded);

        var deprecated = await DeprecateHandler(active, active.Owner).Handle(
            new DeprecateDatasetCommand(active.Project.Id, active.Dataset.Id),
            CancellationToken.None);

        Assert.Equal("Deprecated", deprecated.Status);
        Assert.Contains(active.Activities.Activities, activity =>
            activity.Type == DatasetActivityType.DatasetStatusChanged);

        var withDraft = new DatasetTestContext(
            datasetStatus: DatasetStatus.Active,
            versionStatus: DatasetVersionStatus.Draft);
        await Assert.ThrowsAsync<ConflictException>(() => DeprecateHandler(withDraft, withDraft.Owner).Handle(
            new DeprecateDatasetCommand(withDraft.Project.Id, withDraft.Dataset.Id),
            CancellationToken.None));

        await Assert.ThrowsAsync<ForbiddenException>(() => DeprecateHandler(active, active.Collaborator).Handle(
            new DeprecateDatasetCommand(active.Project.Id, active.Dataset.Id),
            CancellationToken.None));

        var draft = new DatasetTestContext(datasetStatus: DatasetStatus.Draft);
        await Assert.ThrowsAsync<DomainException>(() => DeprecateHandler(draft, draft.Owner).Handle(
            new DeprecateDatasetCommand(draft.Project.Id, draft.Dataset.Id),
            CancellationToken.None));
    }

    [Fact]
    public async Task ArchiveDataset_DiscardsDraftInSameOperationAndKeepsRevision()
    {
        var context = new DatasetTestContext(
            datasetStatus: DatasetStatus.Active,
            versionStatus: DatasetVersionStatus.Draft);

        var result = await ArchiveHandler(context, context.Owner).Handle(
            new ArchiveDatasetCommand(context.Project.Id, context.Dataset.Id),
            CancellationToken.None);

        Assert.Equal("Archived", result.Status);
        Assert.Null(result.DraftVersionNumber);
        Assert.Equal(DatasetVersionStatus.Discarded, context.Version.Status);
        Assert.Equal(context.Clock.UtcNow, context.Version.DiscardedAtUtc);
        Assert.Equal(1, context.Version.ContentRevision);
        Assert.Contains(context.Activities.Activities, activity =>
            activity.Type == DatasetActivityType.VersionDiscarded);
        Assert.Contains(context.Activities.Activities, activity =>
            activity.Type == DatasetActivityType.DatasetStatusChanged);

        await Assert.ThrowsAsync<ConflictException>(() => ArchiveHandler(context, context.Admin).Handle(
            new ArchiveDatasetCommand(context.Project.Id, context.Dataset.Id),
            CancellationToken.None));
    }

    [Fact]
    public async Task ArchiveDataset_CollaboratorIsForbidden()
    {
        var context = new DatasetTestContext();

        await Assert.ThrowsAsync<ForbiddenException>(() => ArchiveHandler(context, context.Collaborator).Handle(
            new ArchiveDatasetCommand(context.Project.Id, context.Dataset.Id),
            CancellationToken.None));

        Assert.Equal(DatasetStatus.Draft, context.Dataset.Status);
    }

    [Fact]
    public async Task DeleteDataset_SoftDeletesAndAdminAuditWorksButNormalAccessIsNotFound()
    {
        var context = new DatasetTestContext();
        await context.Documents.AddRangeAsync(
        [
            DatasetDocument.Create(context.Version.Id, "متن فارسی", "doc-1")
        ]);

        await DeleteHandler(context, context.Owner).Handle(
            new DeleteDatasetCommand(context.Project.Id, context.Dataset.Id),
            CancellationToken.None);

        Assert.True(context.Dataset.IsDeleted);
        Assert.Equal(context.Clock.UtcNow, context.Dataset.DeletedAtUtc);
        Assert.Equal(context.OwnerId, context.Dataset.DeletedByUserId);
        Assert.Equal(DatasetStatus.Draft, context.Dataset.Status);
        Assert.Contains(context.Activities.Activities, activity =>
            activity.Type == DatasetActivityType.DatasetDeleted);

        await Assert.ThrowsAsync<NotFoundException>(() => GetHandler(context, context.Owner).Handle(
            new GetDatasetQuery(context.Project.Id, context.Dataset.Id),
            CancellationToken.None));

        await Assert.ThrowsAsync<NotFoundException>(() => GetHandler(context, context.Admin).Handle(
            new GetDatasetQuery(context.Project.Id, context.Dataset.Id),
            CancellationToken.None));

        await Assert.ThrowsAsync<ForbiddenException>(() => GetHandler(context, context.Owner).Handle(
            new GetDatasetQuery(context.Project.Id, context.Dataset.Id, IncludeDeleted: true),
            CancellationToken.None));

        var audit = await GetHandler(context, context.Admin).Handle(
            new GetDatasetQuery(context.Project.Id, context.Dataset.Id, IncludeDeleted: true),
            CancellationToken.None);
        Assert.Equal(context.Dataset.Id, audit.Id);

        var auditList = await ListHandler(context, context.Admin).Handle(
            new ListDatasetsQuery(context.Project.Id, IncludeDeleted: true),
            CancellationToken.None);
        Assert.Contains(auditList.Items, item => item.Id == context.Dataset.Id);

        var activity = await ActivityHandler(context, context.Admin).Handle(
            new GetDatasetActivityQuery(context.Project.Id, context.Dataset.Id, IncludeDeleted: true),
            CancellationToken.None);
        Assert.Contains(activity.Items, item => item.Type == nameof(DatasetActivityType.DatasetDeleted));

        var deleted = await new ListDeletedDatasetsQueryHandler(context.Datasets, context.Admin).Handle(
            new ListDeletedDatasetsQuery(),
            CancellationToken.None);
        var deletedItem = Assert.Single(deleted.Items, item => item.Id == context.Dataset.Id);
        Assert.Equal(context.OwnerId, deletedItem.DeletedByUserId);

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            new ListDeletedDatasetsQueryHandler(context.Datasets, context.Owner).Handle(
                new ListDeletedDatasetsQuery(),
                CancellationToken.None));
    }

    [Fact]
    public async Task DatasetHiddenBySoftDeletedProject_IsNotFoundNormallyAndAbsentFromDeletedList()
    {
        var context = new DatasetTestContext();
        context.Project.MarkDeleted(context.Clock.UtcNow, context.OwnerId);

        await Assert.ThrowsAsync<NotFoundException>(() => GetHandler(context, context.Admin).Handle(
            new GetDatasetQuery(context.Project.Id, context.Dataset.Id),
            CancellationToken.None));

        var adminAudit = await GetHandler(context, context.Admin).Handle(
            new GetDatasetQuery(context.Project.Id, context.Dataset.Id, IncludeDeleted: true),
            CancellationToken.None);
        Assert.Equal(context.Dataset.Id, adminAudit.Id);

        var deleted = await new ListDeletedDatasetsQueryHandler(context.Datasets, context.Admin).Handle(
            new ListDeletedDatasetsQuery(),
            CancellationToken.None);
        Assert.DoesNotContain(deleted.Items, item => item.Id == context.Dataset.Id);
    }

    [Fact]
    public async Task DeleteDataset_CollaboratorAndReviewerAreForbidden()
    {
        var context = new DatasetTestContext();

        await Assert.ThrowsAsync<ForbiddenException>(() => DeleteHandler(context, context.Collaborator).Handle(
            new DeleteDatasetCommand(context.Project.Id, context.Dataset.Id),
            CancellationToken.None));
        await Assert.ThrowsAsync<ForbiddenException>(() => DeleteHandler(context, context.ReviewerMember).Handle(
            new DeleteDatasetCommand(context.Project.Id, context.Dataset.Id),
            CancellationToken.None));

        Assert.False(context.Dataset.IsDeleted);
    }

    [Fact]
    public async Task WriteUseCases_RequireAuthentication()
    {
        var context = new DatasetTestContext();
        var unknown = DatasetTestContext.User(null);

        await Assert.ThrowsAsync<UnauthorizedException>(() => CreateHandler(context, unknown).Handle(
            new CreateDatasetCommand(context.Project.Id, "Dataset", null, "fa"),
            CancellationToken.None));

        await Assert.ThrowsAsync<UnauthorizedException>(() => DeleteHandler(context, unknown).Handle(
            new DeleteDatasetCommand(context.Project.Id, context.Dataset.Id),
            CancellationToken.None));
    }
}
