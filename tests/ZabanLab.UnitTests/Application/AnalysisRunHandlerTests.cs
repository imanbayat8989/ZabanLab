using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Models.Ai;
using ZabanLab.Application.Modules.TextAnalysis.AnalysisRuns.CreateAnalysisRun;
using ZabanLab.Application.Modules.TextAnalysis.AnalysisRuns.GetAnalysisRun;
using ZabanLab.Application.Modules.TextAnalysis.AnalysisRuns.ListAnalysisResults;
using ZabanLab.Application.Modules.TextAnalysis.AnalysisRuns.ListAnalysisRuns;
using ZabanLab.Application.Modules.TextAnalysis.Contracts;
using ZabanLab.Domain.Modules.Datasets;
using ZabanLab.Domain.Modules.Projects;
using ZabanLab.Domain.Modules.TextAnalysis;
using ZabanLab.UnitTests.TestDoubles;

namespace ZabanLab.UnitTests.Application;

public sealed class AnalysisRunHandlerTests
{
    private static CreateAnalysisRunCommandHandler CreateHandler(
        AnalysisTestContext context,
        FakeCurrentUser user) =>
        new(
            context.Dataset.Datasets,
            context.Dataset.Versions,
            context.Dataset.Documents,
            context.Runs,
            context.Dataset.Projects,
            context.Dataset.Members,
            user);

    private static ListAnalysisRunsQueryHandler ListHandler(
        AnalysisTestContext context,
        FakeCurrentUser user) =>
        new(
            context.Dataset.Datasets,
            context.Dataset.Versions,
            context.Runs,
            context.Dataset.Projects,
            context.Dataset.Members,
            user);

    private static GetAnalysisRunQueryHandler GetHandler(
        AnalysisTestContext context,
        FakeCurrentUser user) =>
        new(
            context.Dataset.Datasets,
            context.Dataset.Versions,
            context.Runs,
            context.Dataset.Projects,
            context.Dataset.Members,
            user);

    private static ListAnalysisResultsQueryHandler ResultsHandler(
        AnalysisTestContext context,
        FakeCurrentUser user) =>
        new(
            context.Dataset.Datasets,
            context.Dataset.Versions,
            context.Runs,
            context.Results,
            context.Dataset.Projects,
            context.Dataset.Members,
            user);

    [Fact]
    public async Task Create_ValidPublishedVersion_ReturnsPendingRunWithSnapshot()
    {
        var context = new AnalysisTestContext();
        context.Dataset.SeedDocument("doc-1", "متن اول");
        context.Dataset.SeedDocument("doc-2", "متن دوم");

        var run = await CreateHandler(context, context.Dataset.Owner).Handle(
            new CreateAnalysisRunCommand(
                context.Dataset.Project.Id,
                context.Dataset.Dataset.Id,
                1,
                Options: new PersianNlpOptions { DigitPolicy = "persian", RemoveDiacritics = true }),
            CancellationToken.None);

        Assert.Equal("Pending", run.Status);
        Assert.Equal("TextPreprocessing", run.AnalysisType);
        Assert.Equal(context.Dataset.Project.Id, run.ProjectId);
        Assert.Equal(context.Dataset.Dataset.Id, run.DatasetId);
        Assert.Equal(context.Dataset.Version.Id, run.DatasetVersionId);
        Assert.Equal(1, run.DatasetVersionNumber);
        Assert.Equal(context.Dataset.Version.ContentRevision, run.ContentRevision);
        Assert.Equal(2, run.InputCount);
        Assert.Equal(0, run.ProcessedCount);
        Assert.Equal(context.Dataset.OwnerId, run.RequestedByUserId);
        Assert.Null(run.OutputSummary);
        Assert.Equal(64, run.ConfigurationHash.Length);

        var stored = Assert.Single(context.Store.Runs);
        Assert.NotNull(AnalysisJson.Deserialize<Dictionary<string, object>>(stored.ConfigurationSnapshot));
        Assert.NotEqual(new string('a', 64), stored.ConfigurationHash);

        var normalization = AnalysisConfiguration.TryReadNormalization(stored.ConfigurationSnapshot);
        Assert.NotNull(normalization);
        Assert.Equal("persian", normalization.DigitPolicy);
        Assert.True(normalization.RemoveDiacritics);
    }

    [Theory]
    [InlineData(DatasetVersionStatus.Draft)]
    [InlineData(DatasetVersionStatus.Discarded)]
    public async Task Create_NonPublishedVersion_IsRejected(DatasetVersionStatus status)
    {
        var dataset = new DatasetTestContext(
            datasetStatus: DatasetStatus.Draft,
            versionStatus: status);
        var context = new AnalysisTestContext(dataset);

        await Assert.ThrowsAsync<ConflictException>(() =>
            CreateHandler(context, dataset.Owner).Handle(
                new CreateAnalysisRunCommand(
                    dataset.Project.Id,
                    dataset.Dataset.Id,
                    1),
                CancellationToken.None));
        Assert.Empty(context.Store.Runs);
    }

    [Fact]
    public async Task Create_MissingVersion_IsRejected()
    {
        var context = new AnalysisTestContext();

        await Assert.ThrowsAsync<NotFoundException>(() =>
            CreateHandler(context, context.Dataset.Owner).Handle(
                new CreateAnalysisRunCommand(
                    context.Dataset.Project.Id,
                    context.Dataset.Dataset.Id,
                    2),
                CancellationToken.None));
    }

    [Fact]
    public async Task Create_UnauthorizedCallers_AreRejected()
    {
        var context = new AnalysisTestContext();
        context.Dataset.SeedDocument("doc-1", "متن");

        foreach (var user in new[]
                 {
                     context.Dataset.Viewer,
                     context.Dataset.ReviewerMember,
                     context.Dataset.OutsiderResearcher,
                     context.Dataset.OutsiderReviewer
                 })
        {
            await Assert.ThrowsAsync<ForbiddenException>(() =>
                CreateHandler(context, user).Handle(
                    new CreateAnalysisRunCommand(
                        context.Dataset.Project.Id,
                        context.Dataset.Dataset.Id,
                        1),
                    CancellationToken.None));
        }

        Assert.Empty(context.Store.Runs);
    }

    [Fact]
    public async Task Create_OwnerCollaboratorAndAdmin_AreAllowed()
    {
        var context = new AnalysisTestContext();
        context.Dataset.SeedDocument("doc-1", "متن");

        var ownerRun = await CreateHandler(context, context.Dataset.Owner).Handle(
            new CreateAnalysisRunCommand(
                context.Dataset.Project.Id,
                context.Dataset.Dataset.Id,
                1,
                Options: new PersianNlpOptions { DigitPolicy = "latin" }),
            CancellationToken.None);
        var collaboratorRun = await CreateHandler(context, context.Dataset.Collaborator).Handle(
            new CreateAnalysisRunCommand(
                context.Dataset.Project.Id,
                context.Dataset.Dataset.Id,
                1,
                Options: new PersianNlpOptions { WhitespaceMode = "preserve" }),
            CancellationToken.None);
        var adminRun = await CreateHandler(context, context.Dataset.Admin).Handle(
            new CreateAnalysisRunCommand(
                context.Dataset.Project.Id,
                context.Dataset.Dataset.Id,
                1,
                Options: new PersianNlpOptions { LowercaseEnglish = true }),
            CancellationToken.None);

        Assert.Equal(3, context.Store.Runs.Count);
        Assert.NotEqual(ownerRun.Id, collaboratorRun.Id);
        Assert.NotEqual(collaboratorRun.Id, adminRun.Id);
    }

    [Fact]
    public async Task Create_EmptyPublishedVersion_IsRejected()
    {
        var context = new AnalysisTestContext();

        await Assert.ThrowsAsync<ConflictException>(() =>
            CreateHandler(context, context.Dataset.Owner).Handle(
                new CreateAnalysisRunCommand(
                    context.Dataset.Project.Id,
                    context.Dataset.Dataset.Id,
                    1),
                CancellationToken.None));
    }

    [Fact]
    public async Task Create_ActiveDuplicate_IsRejectedButDifferentConfigAndFinishedRunsAreAllowed()
    {
        var context = new AnalysisTestContext();
        context.Dataset.SeedDocument("doc-1", "متن");
        var owner = context.Dataset.Owner;

        var first = await CreateHandler(context, owner).Handle(
            new CreateAnalysisRunCommand(
                context.Dataset.Project.Id,
                context.Dataset.Dataset.Id,
                1),
            CancellationToken.None);

        await Assert.ThrowsAsync<ConflictException>(() => CreateHandler(context, owner).Handle(
            new CreateAnalysisRunCommand(
                context.Dataset.Project.Id,
                context.Dataset.Dataset.Id,
                1),
            CancellationToken.None));

        await CreateHandler(context, owner).Handle(
            new CreateAnalysisRunCommand(
                context.Dataset.Project.Id,
                context.Dataset.Dataset.Id,
                1,
                Options: new PersianNlpOptions { RemovePunctuation = true }),
            CancellationToken.None);

        var stored = context.Store.FindRun(first.Id)!;
        stored.StartProcessing("worker-1", context.Dataset.Clock.UtcNow, context.Dataset.Clock.UtcNow.AddMinutes(2));
        stored.SetProcessingMetadata(
            "worker-1", "persian_standard-1.0.0", "0.1.0", "python-configuration-hash", "hazm", "0.12.1", "1");
        stored.UpdateProgress("worker-1", 1, 0);
        stored.Complete(
            "worker-1",
            "persian_standard-1.0.0",
            "0.1.0",
            "{}",
            "1.0.0",
            context.Dataset.Clock.UtcNow.AddMinutes(1));

        var next = await CreateHandler(context, owner).Handle(
            new CreateAnalysisRunCommand(
                context.Dataset.Project.Id,
                context.Dataset.Dataset.Id,
                1),
            CancellationToken.None);

        Assert.NotEqual(first.Id, next.Id);
        Assert.Equal(3, context.Store.Runs.Count);
    }

    [Fact]
    public async Task Create_UnsupportedAnalysisType_IsRejected()
    {
        var context = new AnalysisTestContext();
        context.Dataset.SeedDocument("doc-1", "متن");

        await Assert.ThrowsAsync<RequestValidationException>(() =>
            CreateHandler(context, context.Dataset.Owner).Handle(
                new CreateAnalysisRunCommand(
                    context.Dataset.Project.Id,
                    context.Dataset.Dataset.Id,
                    1,
                    AnalysisType: "HateSpeech"),
                CancellationToken.None));

        var validator = new CreateAnalysisRunCommandValidator();
        var result = validator.Validate(new CreateAnalysisRunCommand(
            context.Dataset.Project.Id,
            context.Dataset.Dataset.Id,
            1,
            AnalysisType: "HateSpeech"));
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.PropertyName == "AnalysisType");
    }

    [Fact]
    public async Task Reads_ReturnRunsAndResultsWithPublishedOnlyAndAuthorizationRules()
    {
        var context = new AnalysisTestContext();
        context.Dataset.SeedDocument("doc-1", "متن اول");
        context.Dataset.SeedDocument("doc-2", "متن دوم");
        var owner = context.Dataset.Owner;

        var created = await CreateHandler(context, owner).Handle(
            new CreateAnalysisRunCommand(
                context.Dataset.Project.Id,
                context.Dataset.Dataset.Id,
                1),
            CancellationToken.None);
        var run = context.Store.FindRun(created.Id)!;
        run.StartProcessing("worker-1", context.Dataset.Clock.UtcNow, context.Dataset.Clock.UtcNow.AddMinutes(2));
        var orderedDocuments = context.Dataset.Documents.Documents
            .OrderBy(document => document.CreatedAtUtc)
            .ThenBy(document => document.Id)
            .ToArray();
        var firstDoc = orderedDocuments[0];
        var secondDoc = orderedDocuments[1];
        var metrics = new AnalysisDocumentMetrics(
            8, 4, 16, 8, 4, 16, 1, 1, 2, 2, 2, 2, 2.5, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        await context.Runs.SaveDocumentResultAsync(
            run.Id,
            "worker-1",
            run.LeaseGeneration,
            AnalysisDocumentResult.CreateCompleted(
                run.Id, firstDoc.Id, firstDoc.ExternalId, firstDoc.TextHash, 1, metrics),
            TimeSpan.FromMinutes(2));
        await context.Runs.SaveDocumentResultAsync(
            run.Id,
            "worker-1",
            run.LeaseGeneration,
            AnalysisDocumentResult.CreateCompleted(
                run.Id, secondDoc.Id, secondDoc.ExternalId, secondDoc.TextHash, 2, metrics),
            TimeSpan.FromMinutes(2));
        run.SetProcessingMetadata(
            "worker-1", "persian_standard-1.0.0", "0.1.0", "python-config", "hazm", "0.12.1", "1");
        run.Complete(
            "worker-1",
            "persian_standard-1.0.0",
            "0.1.0",
            AnalysisJson.Serialize(new AnalysisOutputSummary(
                "1.0.0", 2, 2, 0, 16, 8, 32, 16, 8, 32, 2, 2, 4, 4, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
                "persian_standard-1.0.0", "0.1.0", "python-config", "hazm", "0.12.1", "1")),
            "1.0.0",
            context.Dataset.Clock.UtcNow.AddMinutes(1));

        var list = await ListHandler(context, context.Dataset.Viewer).Handle(
            new ListAnalysisRunsQuery(
                context.Dataset.Project.Id,
                context.Dataset.Dataset.Id,
                1,
                Page: 1,
                PageSize: 10),
            CancellationToken.None);
        var summary = Assert.Single(list.Items);
        Assert.Equal("Completed", summary.Status);
        Assert.Equal(2, summary.InputCount);

        var detail = await GetHandler(context, context.Dataset.ReviewerMember).Handle(
            new GetAnalysisRunQuery(
                context.Dataset.Project.Id,
                context.Dataset.Dataset.Id,
                1,
                run.Id),
            CancellationToken.None);
        Assert.Equal("Completed", detail.Status);
        Assert.NotNull(detail.OutputSummary);
        Assert.Equal(16, detail.OutputSummary!.TotalRawCharacters);
        Assert.Equal("persian_standard-1.0.0", detail.PipelineVersion);

        var page = await ResultsHandler(context, context.Dataset.Viewer).Handle(
            new ListAnalysisResultsQuery(
                context.Dataset.Project.Id,
                context.Dataset.Dataset.Id,
                1,
                run.Id,
                Page: 1,
                PageSize: 1),
            CancellationToken.None);
        Assert.Equal(2, page.TotalCount);
        Assert.Equal(2, page.TotalPages);
        Assert.Equal(firstDoc.ExternalId, Assert.Single(page.Items).ExternalId);

        var secondPage = await ResultsHandler(context, context.Dataset.Viewer).Handle(
            new ListAnalysisResultsQuery(
                context.Dataset.Project.Id,
                context.Dataset.Dataset.Id,
                1,
                run.Id,
                Page: 2,
                PageSize: 1),
            CancellationToken.None);
        Assert.Equal(secondDoc.ExternalId, Assert.Single(secondPage.Items).ExternalId);

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            ListHandler(context, context.Dataset.OutsiderResearcher).Handle(
                new ListAnalysisRunsQuery(
                    context.Dataset.Project.Id,
                    context.Dataset.Dataset.Id,
                    1),
                CancellationToken.None));
        await Assert.ThrowsAsync<ForbiddenException>(() =>
            GetHandler(context, context.Dataset.OutsiderReviewer).Handle(
                new GetAnalysisRunQuery(
                    context.Dataset.Project.Id,
                    context.Dataset.Dataset.Id,
                    1,
                    run.Id),
                CancellationToken.None));
        await Assert.ThrowsAsync<NotFoundException>(() =>
            GetHandler(context, context.Dataset.Owner).Handle(
                new GetAnalysisRunQuery(
                    context.Dataset.Project.Id,
                    context.Dataset.Dataset.Id,
                    1,
                    Guid.CreateVersion7()),
                CancellationToken.None));
    }

    [Fact]
    public async Task Reads_NonPublishedVersion_ReturnNotFound()
    {
        var dataset = new DatasetTestContext(
            datasetStatus: DatasetStatus.Draft,
            versionStatus: DatasetVersionStatus.Draft);
        dataset.SeedDocument("doc-1", "متن");
        var context = new AnalysisTestContext(dataset);

        await Assert.ThrowsAsync<NotFoundException>(() =>
            ListHandler(context, dataset.Owner).Handle(
                new ListAnalysisRunsQuery(dataset.Project.Id, dataset.Dataset.Id, 1),
                CancellationToken.None));
        await Assert.ThrowsAsync<NotFoundException>(() =>
            GetHandler(context, dataset.Owner).Handle(
                new GetAnalysisRunQuery(dataset.Project.Id, dataset.Dataset.Id, 1, Guid.CreateVersion7()),
                CancellationToken.None));
        await Assert.ThrowsAsync<NotFoundException>(() =>
            ResultsHandler(context, dataset.Owner).Handle(
                new ListAnalysisResultsQuery(dataset.Project.Id, dataset.Dataset.Id, 1, Guid.CreateVersion7()),
                CancellationToken.None));
    }

    [Fact]
    public void Configuration_IsCanonicalAndChangesWithOptions()
    {
        var first = AnalysisConfiguration.Create(new PersianNlpOptions());
        var second = AnalysisConfiguration.Create(new PersianNlpOptions());
        var changed = AnalysisConfiguration.Create(new PersianNlpOptions { DigitPolicy = "persian" });

        Assert.Equal(first.Json, second.Json);
        Assert.Equal(first.Hash, second.Hash);
        Assert.NotEqual(first.Hash, changed.Hash);
        Assert.Equal(64, first.Hash.Length);
        Assert.Equal(first.Hash, AnalysisConfiguration.ComputeHash(first.Json));
        Assert.NotNull(AnalysisConfiguration.TryReadNormalization(first.Json));
        Assert.Null(AnalysisConfiguration.TryReadNormalization("not json"));
        Assert.Null(AnalysisConfiguration.TryReadNormalization("{\"contractVersion\":2}"));
        Assert.NotNull(AnalysisConfiguration.TryReadNormalization(first.Json, first.Hash));
        Assert.Null(AnalysisConfiguration.TryReadNormalization(first.Json, changed.Hash));
    }

    [Theory]
    [InlineData(ProjectStatus.Active, true)]
    [InlineData(ProjectStatus.UnderReview, false)]
    [InlineData(ProjectStatus.Approved, false)]
    [InlineData(ProjectStatus.Archived, true)]
    public async Task Create_ProjectStatusPolicy(ProjectStatus status, bool allowed)
    {
        var dataset = new DatasetTestContext(
            datasetStatus: DatasetStatus.Active,
            projectStatus: status,
            versionStatus: DatasetVersionStatus.Published);
        dataset.SeedDocument("doc-1", "متن");
        var context = new AnalysisTestContext(dataset);

        var act = () => CreateHandler(context, dataset.Owner).Handle(
            new CreateAnalysisRunCommand(dataset.Project.Id, dataset.Dataset.Id, 1),
            CancellationToken.None);

        if (allowed)
        {
            var run = await act();
            Assert.Equal("Pending", run.Status);
        }
        else
        {
            await Assert.ThrowsAsync<ConflictException>(act);
        }
    }

    [Fact]
    public async Task Create_SoftDeletedProject_IsRejected()
    {
        var context = new AnalysisTestContext();
        context.Dataset.SeedDocument("doc-1", "متن");
        context.Dataset.Project.MarkDeleted(context.Dataset.Clock.UtcNow, context.Dataset.OwnerId);

        await Assert.ThrowsAsync<NotFoundException>(() =>
            CreateHandler(context, context.Dataset.Owner).Handle(
                new CreateAnalysisRunCommand(
                    context.Dataset.Project.Id,
                    context.Dataset.Dataset.Id,
                    1),
                CancellationToken.None));
    }
}
