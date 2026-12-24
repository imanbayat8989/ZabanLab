using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Modules.Datasets.Documents.AddDatasetDocuments;
using ZabanLab.Application.Modules.Datasets.Documents.DeleteDatasetDocument;
using ZabanLab.Application.Modules.Datasets.Documents.GetDatasetDocument;
using ZabanLab.Application.Modules.Datasets.Documents.ListDatasetDocuments;
using ZabanLab.Application.Modules.Datasets.Documents.UpdateDatasetDocument;
using ZabanLab.Domain.Common;
using ZabanLab.Domain.Modules.Datasets;
using ZabanLab.Domain.Modules.Projects;
using ZabanLab.UnitTests.TestDoubles;

namespace ZabanLab.UnitTests.Application;

public sealed class DatasetDocumentHandlerTests
{
    private static AddDatasetDocumentsCommandHandler AddHandler(
        DatasetTestContext context,
        FakeCurrentUser user) =>
        new(
            context.Datasets,
            context.Versions,
            context.Documents,
            context.Activities,
            context.Projects,
            context.Members,
            context.Workflow,
            user,
            context.Clock);

    private static ListDatasetDocumentsQueryHandler ListHandler(
        DatasetTestContext context,
        FakeCurrentUser user) =>
        new(
            context.Datasets,
            context.Versions,
            context.Documents,
            context.Projects,
            context.Members,
            user);

    private static GetDatasetDocumentQueryHandler GetHandler(
        DatasetTestContext context,
        FakeCurrentUser user) =>
        new(
            context.Datasets,
            context.Versions,
            context.Documents,
            context.Projects,
            context.Members,
            user);

    private static UpdateDatasetDocumentCommandHandler UpdateHandler(
        DatasetTestContext context,
        FakeCurrentUser user) =>
        new(
            context.Datasets,
            context.Versions,
            context.Documents,
            context.Activities,
            context.Projects,
            context.Members,
            context.Workflow,
            user,
            context.Clock);

    private static DeleteDatasetDocumentCommandHandler DeleteHandler(
        DatasetTestContext context,
        FakeCurrentUser user) =>
        new(
            context.Datasets,
            context.Versions,
            context.Documents,
            context.Activities,
            context.Projects,
            context.Members,
            context.Workflow,
            user,
            context.Clock);

    [Fact]
    public async Task AddDocuments_AddsBatchWithExactPersianTextAndOneRevisionIncrement()
    {
        var context = new DatasetTestContext();
        const string firstText = "  سلام\u200Cدنیا\r\n";
        const string secondText = "متن دوم";

        var result = await AddHandler(context, context.Collaborator).Handle(
            new AddDatasetDocumentsCommand(
                context.Project.Id,
                context.Dataset.Id,
                context.Version.VersionNumber,
                [
                    new DatasetDocumentInput(" tweet-1 ", " First ", firstText),
                    new DatasetDocumentInput("tweet-2", null, secondText)
                ]),
            CancellationToken.None);

        Assert.Equal(2, result.AddedCount);
        Assert.Equal(2, result.DocumentIds.Count);
        Assert.Equal(2, context.Documents.Documents.Count);
        Assert.Equal(firstText, context.Documents.Documents[0].Text);
        Assert.Equal("tweet-1", context.Documents.Documents[0].ExternalId);
        Assert.Equal("First", context.Documents.Documents[0].Title);
        Assert.Equal(2, context.Version.ContentRevision);
        Assert.Single(context.Activities.Activities, activity =>
            activity.Type == DatasetActivityType.DocumentsAdded);
        Assert.True(context.Workflow.ProjectLockCalls > 0);
    }

    [Fact]
    public async Task AddDocuments_RejectsEmptyLargeDuplicateAndInvalidBatchesWithoutRevisionChange()
    {
        var context = new DatasetTestContext();
        context.SeedDocument("existing", "Existing text");

        await Assert.ThrowsAsync<RequestValidationException>(() => AddHandler(context, context.Owner).Handle(
            new AddDatasetDocumentsCommand(context.Project.Id, context.Dataset.Id, 1, []),
            CancellationToken.None));

        var tooMany = Enumerable.Range(0, 501)
            .Select(index => new DatasetDocumentInput($"id-{index}", null, "text"))
            .ToArray();
        await Assert.ThrowsAsync<RequestValidationException>(() => AddHandler(context, context.Owner).Handle(
            new AddDatasetDocumentsCommand(context.Project.Id, context.Dataset.Id, 1, tooMany),
            CancellationToken.None));

        await Assert.ThrowsAsync<ConflictException>(() => AddHandler(context, context.Owner).Handle(
            new AddDatasetDocumentsCommand(
                context.Project.Id,
                context.Dataset.Id,
                1,
                [
                    new DatasetDocumentInput("dup", null, "one"),
                    new DatasetDocumentInput(" dup ", null, "two")
                ]),
            CancellationToken.None));

        await Assert.ThrowsAsync<ConflictException>(() => AddHandler(context, context.Collaborator).Handle(
            new AddDatasetDocumentsCommand(
                context.Project.Id,
                context.Dataset.Id,
                1,
                [new DatasetDocumentInput(" existing ", null, "duplicate external id")]),
            CancellationToken.None));

        await Assert.ThrowsAsync<DomainValidationException>(() => AddHandler(context, context.Owner).Handle(
            new AddDatasetDocumentsCommand(
                context.Project.Id,
                context.Dataset.Id,
                1,
                [new DatasetDocumentInput("blank", null, "   ")]),
            CancellationToken.None));

        Assert.Single(context.Documents.Documents);
        Assert.Equal(1, context.Version.ContentRevision);
        Assert.Empty(context.Activities.Activities);
    }

    [Fact]
    public async Task ListAndGetDocuments_ReturnSummaryFullTextSearchAndVisibility()
    {
        var context = new DatasetTestContext();
        await AddHandler(context, context.Owner).Handle(
            new AddDatasetDocumentsCommand(
                context.Project.Id,
                context.Dataset.Id,
                1,
                [
                    new DatasetDocumentInput("ext-1", "Title one", "متن اول"),
                    new DatasetDocumentInput("ext-2", "Title two", "متن دوم")
                ]),
            CancellationToken.None);

        var page = await ListHandler(context, context.ReviewerMember).Handle(
            new ListDatasetDocumentsQuery(context.Project.Id, context.Dataset.Id, 1, Page: 1, PageSize: 1),
            CancellationToken.None);
        Assert.Equal(2, page.TotalCount);
        Assert.Single(page.Items);

        var search = await ListHandler(context, context.ReviewerMember).Handle(
            new ListDatasetDocumentsQuery(context.Project.Id, context.Dataset.Id, 1, Search: "Title two"),
            CancellationToken.None);
        var summary = Assert.Single(search.Items);
        Assert.Equal("ext-2", summary.ExternalId);

        var document = Assert.Single(context.Documents.Documents, item => item.Id == summary.Id);
        var full = await GetHandler(context, context.ReviewerMember).Handle(
            new GetDatasetDocumentQuery(context.Project.Id, context.Dataset.Id, 1, summary.Id),
            CancellationToken.None);
        Assert.Equal(document.Text, full.Text);
        Assert.Equal(document.TextHash, full.TextHash);

        await Assert.ThrowsAsync<ForbiddenException>(() => ListHandler(context, context.Viewer).Handle(
            new ListDatasetDocumentsQuery(context.Project.Id, context.Dataset.Id, 1),
            CancellationToken.None));
        await Assert.ThrowsAsync<ForbiddenException>(() => GetHandler(context, context.Viewer).Handle(
            new GetDatasetDocumentQuery(context.Project.Id, context.Dataset.Id, 1, summary.Id),
            CancellationToken.None));

        await Assert.ThrowsAsync<NotFoundException>(() => GetHandler(context, context.Owner).Handle(
            new GetDatasetDocumentQuery(context.Project.Id, context.Dataset.Id, 1, Guid.CreateVersion7()),
            CancellationToken.None));
    }

    [Fact]
    public async Task UpdateDocument_ReplacesFieldsRecalculatesCountAndHashAndIncrementsExactlyOnce()
    {
        var context = new DatasetTestContext();
        context.SeedDocument("old-ext", "old text", "Old title");
        const string newText = "  متن\u200Cجدید فارسی  ";

        var updated = await UpdateHandler(context, context.Collaborator).Handle(
            new UpdateDatasetDocumentCommand(
                context.Project.Id,
                context.Dataset.Id,
                1,
                context.Documents.Documents[0].Id,
                " new-ext ",
                " New title ",
                newText),
            CancellationToken.None);

        var document = Assert.Single(context.Documents.Documents);
        Assert.Equal("new-ext", updated.ExternalId);
        Assert.Equal("New title", updated.Title);
        Assert.Equal(newText, updated.Text);
        Assert.Equal(newText.Length, updated.CharacterCount);
        Assert.Equal(DatasetDocument.ComputeTextHash(newText), updated.TextHash);
        Assert.Equal(context.Version.Id, document.DatasetVersionId);
        Assert.Equal(2, context.Version.ContentRevision);
        Assert.Single(context.Activities.Activities, activity =>
            activity.Type == DatasetActivityType.DocumentUpdated);

        var identical = await UpdateHandler(context, context.Collaborator).Handle(
            new UpdateDatasetDocumentCommand(
                context.Project.Id,
                context.Dataset.Id,
                1,
                document.Id,
                "new-ext",
                "New title",
                newText),
            CancellationToken.None);

        Assert.Equal(newText, identical.Text);
        Assert.Equal(3, context.Version.ContentRevision);
        Assert.Equal(2, context.Activities.Activities.Count(activity =>
            activity.Type == DatasetActivityType.DocumentUpdated));

        var cleared = await UpdateHandler(context, context.Collaborator).Handle(
            new UpdateDatasetDocumentCommand(
                context.Project.Id,
                context.Dataset.Id,
                1,
                document.Id,
                null,
                null,
                "changed text"),
            CancellationToken.None);

        Assert.Null(cleared.ExternalId);
        Assert.Null(cleared.Title);
        Assert.Equal("changed text", cleared.Text);
        Assert.Equal(4, context.Version.ContentRevision);
        Assert.Equal(3, context.Activities.Activities.Count(activity =>
            activity.Type == DatasetActivityType.DocumentUpdated));
    }

    [Fact]
    public async Task UpdateDocument_RejectsDuplicateExternalIdBlankTextAndInvalidRolesWithoutMutation()
    {
        var context = new DatasetTestContext();
        context.SeedDocument("ext-1", "first text", "First");
        context.SeedDocument("ext-2", "second text", "Second");
        var first = context.Documents.Documents[0];
        var originalHash = first.TextHash;

        await Assert.ThrowsAsync<ConflictException>(() => UpdateHandler(context, context.Owner).Handle(
            new UpdateDatasetDocumentCommand(
                context.Project.Id,
                context.Dataset.Id,
                1,
                first.Id,
                "ext-2",
                "Changed",
                "changed text"),
            CancellationToken.None));

        Assert.Equal("ext-1", first.ExternalId);
        Assert.Equal("first text", first.Text);
        Assert.Equal(originalHash, first.TextHash);
        Assert.Equal(1, context.Version.ContentRevision);

        await Assert.ThrowsAsync<DomainValidationException>(() => UpdateHandler(context, context.Owner).Handle(
            new UpdateDatasetDocumentCommand(
                context.Project.Id,
                context.Dataset.Id,
                1,
                first.Id,
                "ext-1",
                "Changed",
                "   "),
            CancellationToken.None));
        Assert.Equal("first text", first.Text);
        Assert.Equal(1, context.Version.ContentRevision);

        await Assert.ThrowsAsync<ForbiddenException>(() => UpdateHandler(context, context.Viewer).Handle(
            new UpdateDatasetDocumentCommand(
                context.Project.Id,
                context.Dataset.Id,
                1,
                first.Id,
                "ext-1",
                "Viewer",
                "viewer text"),
            CancellationToken.None));
        await Assert.ThrowsAsync<ForbiddenException>(() => UpdateHandler(context, context.ReviewerMember).Handle(
            new UpdateDatasetDocumentCommand(
                context.Project.Id,
                context.Dataset.Id,
                1,
                first.Id,
                "ext-1",
                "Reviewer",
                "reviewer text"),
            CancellationToken.None));
        await Assert.ThrowsAsync<ForbiddenException>(() => UpdateHandler(context, context.OutsiderResearcher).Handle(
            new UpdateDatasetDocumentCommand(
                context.Project.Id,
                context.Dataset.Id,
                1,
                first.Id,
                "ext-1",
                "Outsider",
                "outsider text"),
            CancellationToken.None));
    }

    [Fact]
    public async Task UpdateDocument_RejectsPublishedAndDiscardedVersionsAndLockedProjects()
    {
        var published = new DatasetTestContext(
            datasetStatus: DatasetStatus.Active,
            versionStatus: DatasetVersionStatus.Published);
        published.SeedDocument("ext-1", "published text");
        var publishedDocument = published.Documents.Documents[0];

        await Assert.ThrowsAsync<ConflictException>(() => UpdateHandler(published, published.Owner).Handle(
            new UpdateDatasetDocumentCommand(
                published.Project.Id,
                published.Dataset.Id,
                1,
                publishedDocument.Id,
                "ext-1",
                "Changed",
                "new text"),
            CancellationToken.None));
        Assert.Equal("published text", publishedDocument.Text);
        Assert.Equal(1, published.Version.ContentRevision);

        var discarded = new DatasetTestContext(versionStatus: DatasetVersionStatus.Discarded);
        discarded.SeedDocument("ext-1", "discarded text");
        var discardedDocument = discarded.Documents.Documents[0];
        await Assert.ThrowsAsync<ConflictException>(() => UpdateHandler(discarded, discarded.Owner).Handle(
            new UpdateDatasetDocumentCommand(
                discarded.Project.Id,
                discarded.Dataset.Id,
                1,
                discardedDocument.Id,
                "ext-1",
                "Changed",
                "new text"),
            CancellationToken.None));

        var underReview = new DatasetTestContext(projectStatus: ProjectStatus.UnderReview);
        underReview.SeedDocument("ext-1", "review text");
        var reviewDocument = underReview.Documents.Documents[0];
        await Assert.ThrowsAsync<ConflictException>(() => UpdateHandler(underReview, underReview.Owner).Handle(
            new UpdateDatasetDocumentCommand(
                underReview.Project.Id,
                underReview.Dataset.Id,
                1,
                reviewDocument.Id,
                "ext-1",
                "Changed",
                "new text"),
            CancellationToken.None));
    }

    [Fact]
    public async Task DeleteDocument_RemovesRowIncrementsOnceRecordsActivityAndRejectsBadStates()
    {
        var context = new DatasetTestContext();
        context.SeedDocument("ext-1", "delete me");
        var documentId = context.Documents.Documents[0].Id;

        await Assert.ThrowsAsync<ForbiddenException>(() => DeleteHandler(context, context.Viewer).Handle(
            new DeleteDatasetDocumentCommand(context.Project.Id, context.Dataset.Id, 1, documentId),
            CancellationToken.None));

        await DeleteHandler(context, context.Collaborator).Handle(
            new DeleteDatasetDocumentCommand(context.Project.Id, context.Dataset.Id, 1, documentId),
            CancellationToken.None);

        Assert.Empty(context.Documents.Documents);
        Assert.Equal(2, context.Version.ContentRevision);
        Assert.Single(context.Activities.Activities, activity =>
            activity.Type == DatasetActivityType.DocumentRemoved);

        await Assert.ThrowsAsync<NotFoundException>(() => DeleteHandler(context, context.Owner).Handle(
            new DeleteDatasetDocumentCommand(context.Project.Id, context.Dataset.Id, 1, documentId),
            CancellationToken.None));

        var published = new DatasetTestContext(
            datasetStatus: DatasetStatus.Active,
            versionStatus: DatasetVersionStatus.Published);
        published.SeedDocument("ext-1", "published text");
        await Assert.ThrowsAsync<ConflictException>(() => DeleteHandler(published, published.Owner).Handle(
            new DeleteDatasetDocumentCommand(
                published.Project.Id,
                published.Dataset.Id,
                1,
                published.Documents.Documents[0].Id),
            CancellationToken.None));

    }

    [Fact]
    public void DocumentValidators_RejectInvalidInput()
    {
        var addValidator = new AddDatasetDocumentsCommandValidator();
        var addResult = addValidator.Validate(new AddDatasetDocumentsCommand(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            1,
            []));
        Assert.False(addResult.IsValid);

        var updateValidator = new UpdateDatasetDocumentCommandValidator();
        var updateResult = updateValidator.Validate(new UpdateDatasetDocumentCommand(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            1,
            Guid.CreateVersion7(),
            new string('e', DatasetDocument.ExternalIdMaxLength + 1),
            "title",
            "   "));
        Assert.False(updateResult.IsValid);
        Assert.Contains(updateResult.Errors, error => error.PropertyName == nameof(UpdateDatasetDocumentCommand.ExternalId));
        Assert.Contains(updateResult.Errors, error => error.PropertyName == nameof(UpdateDatasetDocumentCommand.Text));
    }
}
