using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ZabanLab.Domain.Modules.Identity;
using ZabanLab.IntegrationTests.TestSupport;

namespace ZabanLab.IntegrationTests.Endpoints;

[Collection(PostgresCollection.Name)]
public sealed class DatasetEndpointTests
{
    private readonly PostgresApiFactory _factory;
    private readonly HttpClient _anonymous;

    public DatasetEndpointTests(PostgresApiFactory factory)
    {
        _factory = factory;
        _anonymous = factory.CreateClient();
    }

    private Task<DatasetApiUser> CreateUserAsync(string prefix, params string[]? roles) =>
        DatasetApiTestSupport.CreateUserAsync(_factory, _anonymous, prefix, roles);

    [Fact]
    public async Task CreateDataset_CreatesDraftVersion1AndActivity()
    {
        var owner = await CreateUserAsync("dataset-create-owner");
        var projectId = await DatasetApiTestSupport.CreateProjectAsync(
            owner.Client,
            DatasetApiTestSupport.UniqueName("Dataset create project"));

        var response = await owner.Client.PostAsJsonAsync(
            $"/api/v1/projects/{projectId}/datasets",
            new
            {
                name = "Persian Toxicity Tweets v1",
                description = "Curated Persian tweets for toxicity research",
                languageCode = "fa"
            });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(response.Headers.Location);

        var dataset = await response.ReadJsonAsync();
        var datasetId = dataset.GetProperty("id").GetGuid();

        Assert.Equal(projectId, dataset.GetProperty("projectId").GetGuid());
        Assert.Equal("Persian Toxicity Tweets v1", dataset.GetProperty("name").GetString());
        Assert.Equal("Draft", dataset.GetProperty("status").GetString());
        Assert.Equal(1, dataset.GetProperty("latestVersionNumber").GetInt32());
        Assert.Equal(1, dataset.GetProperty("draftVersionNumber").GetInt32());
        Assert.Equal(JsonValueKind.Null, dataset.GetProperty("latestPublishedVersionNumber").ValueKind);
        Assert.EndsWith($"/api/v1/projects/{projectId}/datasets/{datasetId}", response.Headers.Location!.ToString());

        var getDataset = await owner.Client.GetAsync($"/api/v1/projects/{projectId}/datasets/{datasetId}");
        Assert.Equal(HttpStatusCode.OK, getDataset.StatusCode);
        Assert.Equal("Draft", (await getDataset.ReadJsonAsync()).GetProperty("status").GetString());

        var versions = await owner.Client.GetAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions");
        Assert.Equal(HttpStatusCode.OK, versions.StatusCode);
        var versionPage = await versions.ReadJsonAsync();
        Assert.Equal(1, versionPage.GetProperty("totalCount").GetInt32());
        var version = Assert.Single(versionPage.GetProperty("items").EnumerateArray());
        Assert.Equal(1, version.GetProperty("versionNumber").GetInt32());
        Assert.Equal("Draft", version.GetProperty("status").GetString());
        Assert.Equal(1, version.GetProperty("contentRevision").GetInt32());
        Assert.Equal(0, version.GetProperty("documentCount").GetInt32());
        Assert.Equal(0, version.GetProperty("assetCount").GetInt32());

        var versionByNumber = await owner.Client.GetAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1");
        Assert.Equal(HttpStatusCode.OK, versionByNumber.StatusCode);
        Assert.Equal(1, (await versionByNumber.ReadJsonAsync()).GetProperty("contentRevision").GetInt32());

        var activity = await owner.Client.GetAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/activity");
        Assert.Equal(HttpStatusCode.OK, activity.StatusCode);
        var activityTypes = (await activity.ReadJsonAsync()).GetProperty("items").EnumerateArray()
            .Select(item => item.GetProperty("type").GetString())
            .ToArray();
        Assert.Contains("DatasetCreated", activityTypes);
        Assert.Contains("VersionCreated", activityTypes);
    }

    [Fact]
    public async Task ListDatasets_SupportsFilterSearchSortAndPagination()
    {
        var owner = await CreateUserAsync("dataset-list-owner");
        var projectId = await DatasetApiTestSupport.CreateProjectAsync(
            owner.Client,
            DatasetApiTestSupport.UniqueName("Dataset list project"));

        await DatasetApiTestSupport.CreateDatasetAsync(owner.Client, projectId, "Zeta toxicity study");
        await DatasetApiTestSupport.CreateDatasetAsync(owner.Client, projectId, "Alpha sentiment study");
        await DatasetApiTestSupport.CreateDatasetAsync(
            owner.Client,
            projectId,
            "Beta review study",
            description: "Contains a unique searchable phrase");

        var sorted = await owner.Client.GetAsync(
            $"/api/v1/projects/{projectId}/datasets?pageSize=100&sortBy=name&sortDirection=asc");
        Assert.Equal(HttpStatusCode.OK, sorted.StatusCode);
        var sortedPayload = await sorted.ReadJsonAsync();
        var names = sortedPayload.GetProperty("items").EnumerateArray()
            .Select(item => item.GetProperty("name").GetString() ?? string.Empty)
            .ToArray();
        Assert.Equal(
            ["Alpha sentiment study", "Beta review study", "Zeta toxicity study"],
            names);

        var searched = await owner.Client.GetAsync(
            $"/api/v1/projects/{projectId}/datasets?search=searchable");
        var searchedPayload = await searched.ReadJsonAsync();
        Assert.Single(searchedPayload.GetProperty("items").EnumerateArray());

        var paged = await owner.Client.GetAsync(
            $"/api/v1/projects/{projectId}/datasets?page=2&pageSize=2&sortBy=name&sortDirection=asc");
        var pagedPayload = await paged.ReadJsonAsync();
        Assert.Equal(3, pagedPayload.GetProperty("totalCount").GetInt32());
        Assert.Equal(2, pagedPayload.GetProperty("page").GetInt32());
        Assert.Single(pagedPayload.GetProperty("items").EnumerateArray());

        var draftOnly = await owner.Client.GetAsync(
            $"/api/v1/projects/{projectId}/datasets?status=Draft");
        Assert.Equal(3, (await draftOnly.ReadJsonAsync()).GetProperty("totalCount").GetInt32());

        var activeOnly = await owner.Client.GetAsync(
            $"/api/v1/projects/{projectId}/datasets?status=Active");
        Assert.Equal(0, (await activeOnly.ReadJsonAsync()).GetProperty("totalCount").GetInt32());

        var badStatus = await owner.Client.GetAsync(
            $"/api/v1/projects/{projectId}/datasets?status=Unknown");
        Assert.Equal(HttpStatusCode.BadRequest, badStatus.StatusCode);
        Assert.True((await badStatus.ReadJsonAsync()).GetProperty("error").GetProperty("details")
            .TryGetProperty("Status", out _));

        var badPage = await owner.Client.GetAsync(
            $"/api/v1/projects/{projectId}/datasets?pageSize=0");
        Assert.Equal(HttpStatusCode.BadRequest, badPage.StatusCode);
        Assert.True((await badPage.ReadJsonAsync()).GetProperty("error").GetProperty("details")
            .TryGetProperty("PageSize", out _));
    }

    [Fact]
    public async Task UpdateDataset_ReplacesMetadataWithoutChangingContentRevision()
    {
        var owner = await CreateUserAsync("dataset-update-owner");
        var projectId = await DatasetApiTestSupport.CreateProjectAsync(
            owner.Client,
            DatasetApiTestSupport.UniqueName("Dataset update project"));
        var dataset = await DatasetApiTestSupport.CreateDatasetAsync(owner.Client, projectId, "Original name");
        var datasetId = dataset.GetProperty("id").GetGuid();

        var update = await owner.Client.PutAsJsonAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}",
            new
            {
                name = "Renamed dataset",
                description = "Updated description",
                languageCode = "fa-IR"
            });

        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        var updated = await update.ReadJsonAsync();
        Assert.Equal("Renamed dataset", updated.GetProperty("name").GetString());
        Assert.Equal("Updated description", updated.GetProperty("description").GetString());
        Assert.Equal("fa-ir", updated.GetProperty("languageCode").GetString());
        Assert.Equal(1, updated.GetProperty("draftVersionNumber").GetInt32());

        var version = await owner.Client.GetAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1");
        Assert.Equal(1, (await version.ReadJsonAsync()).GetProperty("contentRevision").GetInt32());

        var activity = await owner.Client.GetAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/activity");
        Assert.Contains(
            (await activity.ReadJsonAsync()).GetProperty("items").EnumerateArray(),
            item => item.GetProperty("type").GetString() == "DatasetUpdated");

        var second = await DatasetApiTestSupport.CreateDatasetAsync(owner.Client, projectId, "Second dataset");
        var secondId = second.GetProperty("id").GetGuid();
        var duplicate = await owner.Client.PutAsJsonAsync(
            $"/api/v1/projects/{projectId}/datasets/{secondId}",
            new { name = "Renamed dataset", description = (string?)null, languageCode = "fa" });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

        var invalid = await owner.Client.PutAsJsonAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}",
            new { name = "", description = (string?)null, languageCode = "fa" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.True((await invalid.ReadJsonAsync()).GetProperty("error").GetProperty("details")
            .TryGetProperty("Name", out _));

        var missing = await owner.Client.PutAsJsonAsync(
            $"/api/v1/projects/{projectId}/datasets/{Guid.NewGuid()}",
            new { name = "Missing", description = (string?)null, languageCode = "fa" });
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task Lifecycle_DeprecateArchiveAndImmutabilityAreEnforced()
    {
        var owner = await CreateUserAsync("dataset-lifecycle-owner");
        var projectId = await DatasetApiTestSupport.CreateProjectAsync(
            owner.Client,
            DatasetApiTestSupport.UniqueName("Dataset lifecycle project"));

        var dataset = await DatasetApiTestSupport.CreateDatasetAsync(owner.Client, projectId, "Lifecycle dataset");
        var datasetId = dataset.GetProperty("id").GetGuid();

        await DatasetApiTestSupport.UpdateVersionMetadataAsync(owner.Client, projectId, datasetId, 1);
        var add = await DatasetApiTestSupport.AddDocumentsAsync(
            owner.Client,
            projectId,
            datasetId,
            1,
            new { externalId = "doc-1", title = "Sample", text = "متن آزمایشی برای انتشار" });
        Assert.Equal(HttpStatusCode.Created, add.StatusCode);
        await DatasetApiTestSupport.ValidateAsync(owner.Client, projectId, datasetId, 1);
        var published = await DatasetApiTestSupport.PublishAsync(owner.Client, projectId, datasetId, 1);
        Assert.Equal("Published", published.GetProperty("status").GetString());

        var activeDataset = await owner.Client.GetAsync($"/api/v1/projects/{projectId}/datasets/{datasetId}");
        var activePayload = await activeDataset.ReadJsonAsync();
        Assert.Equal("Active", activePayload.GetProperty("status").GetString());
        Assert.Equal(1, activePayload.GetProperty("latestPublishedVersionNumber").GetInt32());
        Assert.Equal(JsonValueKind.Null, activePayload.GetProperty("draftVersionNumber").ValueKind);

        var deprecate = await owner.Client.PostAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/deprecate",
            null);
        Assert.Equal(HttpStatusCode.OK, deprecate.StatusCode);
        Assert.Equal("Deprecated", (await deprecate.ReadJsonAsync()).GetProperty("status").GetString());

        var createVersion = await owner.Client.PostAsJsonAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions",
            new { description = "Should not be allowed" });
        Assert.Equal(HttpStatusCode.Conflict, createVersion.StatusCode);

        var updateDeprecated = await owner.Client.PutAsJsonAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}",
            new { name = "Lifecycle dataset", description = "Changed", languageCode = "fa" });
        Assert.Equal(HttpStatusCode.Conflict, updateDeprecated.StatusCode);

        var archive = await owner.Client.PostAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/archive",
            null);
        Assert.Equal(HttpStatusCode.OK, archive.StatusCode);
        Assert.Equal("Archived", (await archive.ReadJsonAsync()).GetProperty("status").GetString());

        var archiveAgain = await owner.Client.PostAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/archive",
            null);
        Assert.Equal(HttpStatusCode.Conflict, archiveAgain.StatusCode);

        var publishedVersion = await owner.Client.GetAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1");
        Assert.Equal("Published", (await publishedVersion.ReadJsonAsync()).GetProperty("status").GetString());

        // Archive of a dataset with a Draft version discards that Draft in one step.
        var draftDataset = await DatasetApiTestSupport.CreateDatasetAsync(
            owner.Client,
            projectId,
            "Archive Draft dataset");
        var draftId = draftDataset.GetProperty("id").GetGuid();
        var archiveDraft = await owner.Client.PostAsync(
            $"/api/v1/projects/{projectId}/datasets/{draftId}/archive",
            null);
        Assert.Equal(HttpStatusCode.OK, archiveDraft.StatusCode);
        var archivedDraftPayload = await archiveDraft.ReadJsonAsync();
        Assert.Equal("Archived", archivedDraftPayload.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, archivedDraftPayload.GetProperty("draftVersionNumber").ValueKind);

        var discarded = await owner.Client.GetAsync(
            $"/api/v1/projects/{projectId}/datasets/{draftId}/versions/1");
        Assert.Equal("Discarded", (await discarded.ReadJsonAsync()).GetProperty("status").GetString());

        var updateDiscarded = await owner.Client.PutAsJsonAsync(
            $"/api/v1/projects/{projectId}/datasets/{draftId}/versions/1",
            new
            {
                description = "Attempt",
                source = "Source",
                license = "CC-BY-4.0",
                sourceUrl = "https://example.org/source",
                citation = "Citation"
            });
        Assert.Equal(HttpStatusCode.Conflict, updateDiscarded.StatusCode);
    }

    [Fact]
    public async Task SoftDelete_HidesDatasetAndAllowsAdministratorAudit()
    {
        var owner = await CreateUserAsync("dataset-delete-owner");
        var admin = await CreateUserAsync("dataset-delete-admin", RoleNames.Administrator);
        var projectId = await DatasetApiTestSupport.CreateProjectAsync(
            owner.Client,
            DatasetApiTestSupport.UniqueName("Dataset delete project"));
        var dataset = await DatasetApiTestSupport.CreateDatasetAsync(owner.Client, projectId, "Deleted dataset");
        var datasetId = dataset.GetProperty("id").GetGuid();

        var delete = await owner.Client.DeleteAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}");
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);

        Assert.Equal(HttpStatusCode.NotFound,
            (await owner.Client.GetAsync($"/api/v1/projects/{projectId}/datasets/{datasetId}")).StatusCode);

        var normalList = await owner.Client.GetAsync($"/api/v1/projects/{projectId}/datasets");
        Assert.Equal(0, (await normalList.ReadJsonAsync()).GetProperty("totalCount").GetInt32());

        Assert.Equal(HttpStatusCode.Forbidden,
            (await owner.Client.GetAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}?includeDeleted=true")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await owner.Client.GetAsync(
                $"/api/v1/projects/{projectId}/datasets?includeDeleted=true")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await owner.Client.GetAsync("/api/v1/datasets/deleted")).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound,
            (await admin.Client.GetAsync($"/api/v1/projects/{projectId}/datasets/{datasetId}")).StatusCode);

        var auditGet = await admin.Client.GetAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}?includeDeleted=true");
        Assert.Equal(HttpStatusCode.OK, auditGet.StatusCode);
        Assert.Equal("Deleted dataset", (await auditGet.ReadJsonAsync()).GetProperty("name").GetString());

        var auditList = await admin.Client.GetAsync(
            $"/api/v1/projects/{projectId}/datasets?includeDeleted=true&pageSize=100");
        Assert.Contains(
            (await auditList.ReadJsonAsync()).GetProperty("items").EnumerateArray(),
            item => item.GetProperty("id").GetGuid() == datasetId);

        var deleted = await admin.Client.GetAsync("/api/v1/datasets/deleted?pageSize=100");
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        var deletedItem = Assert.Single(
            (await deleted.ReadJsonAsync()).GetProperty("items").EnumerateArray(),
            item => item.GetProperty("id").GetGuid() == datasetId);
        Assert.Equal(owner.UserId, deletedItem.GetProperty("deletedByUserId").GetGuid());
        Assert.Equal("Deleted dataset", deletedItem.GetProperty("name").GetString());

        // A soft-deleted name is free for a live dataset.
        var reused = await owner.Client.PostAsJsonAsync(
            $"/api/v1/projects/{projectId}/datasets",
            new { name = "Deleted dataset", description = "Reused name", languageCode = "fa" });
        Assert.Equal(HttpStatusCode.Created, reused.StatusCode);
    }

    [Fact]
    public async Task ProjectStatus_BlocksDatasetWritesButAllowsReads()
    {
        var owner = await CreateUserAsync("dataset-project-status-owner");
        var reviewer = await CreateUserAsync("dataset-project-status-reviewer", RoleNames.Reviewer);
        var projectId = await DatasetApiTestSupport.CreateProjectAsync(
            owner.Client,
            DatasetApiTestSupport.UniqueName("Dataset project status"));

        await DatasetApiTestSupport.AddMemberAsync(owner.Client, projectId, reviewer.UserId, "Reviewer");
        var dataset = await DatasetApiTestSupport.CreateDatasetAsync(owner.Client, projectId, "Frozen dataset");
        var datasetId = dataset.GetProperty("id").GetGuid();

        var submit = await owner.Client.PostAsync($"/api/v1/projects/{projectId}/submit-for-review", null);
        Assert.Equal(HttpStatusCode.OK, submit.StatusCode);
        Assert.Equal("UnderReview", (await submit.ReadJsonAsync()).GetProperty("status").GetString());

        Assert.Equal(HttpStatusCode.OK,
            (await owner.Client.GetAsync($"/api/v1/projects/{projectId}/datasets/{datasetId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await owner.Client.GetAsync($"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1")).StatusCode);

        var createDataset = await owner.Client.PostAsJsonAsync(
            $"/api/v1/projects/{projectId}/datasets",
            new { name = "Blocked create", description = (string?)null, languageCode = "fa" });
        Assert.Equal(HttpStatusCode.Conflict, createDataset.StatusCode);

        var updateDataset = await owner.Client.PutAsJsonAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}",
            new { name = "Frozen dataset", description = "Blocked edit", languageCode = "fa" });
        Assert.Equal(HttpStatusCode.Conflict, updateDataset.StatusCode);

        var updateVersion = await owner.Client.PutAsJsonAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1",
            new
            {
                description = "Blocked",
                source = "Source",
                license = "CC-BY-4.0",
                sourceUrl = "https://example.org/source",
                citation = "Citation"
            });
        Assert.Equal(HttpStatusCode.Conflict, updateVersion.StatusCode);

        Assert.Equal(HttpStatusCode.Conflict,
            (await DatasetApiTestSupport.AddDocumentsAsync(
                owner.Client,
                projectId,
                datasetId,
                1,
                new { externalId = "doc-1", title = "Blocked", text = "Blocked write" })).StatusCode);

        Assert.Equal(HttpStatusCode.Conflict,
            (await owner.Client.PostAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1/validate",
                null)).StatusCode);

        Assert.Equal(HttpStatusCode.Conflict,
            (await owner.Client.DeleteAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}")).StatusCode);

        Assert.Equal(HttpStatusCode.Conflict,
            (await owner.Client.PostAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}/archive",
                null)).StatusCode);

        var withdraw = await owner.Client.PostAsync($"/api/v1/projects/{projectId}/withdraw-review", null);
        Assert.Equal(HttpStatusCode.OK, withdraw.StatusCode);
        var editAfterWithdraw = await owner.Client.PutAsJsonAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}",
            new { name = "Frozen dataset", description = "Allowed edit", languageCode = "fa" });
        Assert.Equal(HttpStatusCode.OK, editAfterWithdraw.StatusCode);

        // Archive project: dataset writes remain blocked, reads still succeed.
        var archiveProject = await owner.Client.PutAsJsonAsync($"/api/v1/projects/{projectId}", new
        {
            name = "Dataset project status",
            description = "Dataset API integration project",
            objectives = "Test dataset management endpoints",
            methodology = "Integration test",
            status = "Archived"
        });
        Assert.Equal(HttpStatusCode.OK, archiveProject.StatusCode);

        Assert.Equal(HttpStatusCode.OK,
            (await owner.Client.GetAsync($"/api/v1/projects/{projectId}/datasets/{datasetId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await DatasetApiTestSupport.AddDocumentsAsync(
                owner.Client,
                projectId,
                datasetId,
                1,
                new { externalId = "doc-1", title = "Blocked", text = "Blocked in archive" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await owner.Client.PostAsJsonAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions",
                new { description = "Blocked in archive" })).StatusCode);
    }

    [Fact]
    public async Task InvalidIdsMismatchedParentsAndUnauthenticatedAccessAreRejected()
    {
        var owner = await CreateUserAsync("dataset-invalid-owner");
        var outsider = await CreateUserAsync("dataset-invalid-outsider");
        var globalReviewer = await CreateUserAsync("dataset-invalid-global-reviewer", RoleNames.Reviewer);
        var projectOne = await DatasetApiTestSupport.CreateProjectAsync(
            owner.Client,
            DatasetApiTestSupport.UniqueName("Dataset parent one"));
        var projectTwo = await DatasetApiTestSupport.CreateProjectAsync(
            owner.Client,
            DatasetApiTestSupport.UniqueName("Dataset parent two"));
        var dataset = await DatasetApiTestSupport.CreateDatasetAsync(owner.Client, projectOne, "Parent test dataset");
        var datasetId = dataset.GetProperty("id").GetGuid();

        var add = await DatasetApiTestSupport.AddDocumentsAsync(
            owner.Client,
            projectOne,
            datasetId,
            1,
            new { externalId = "doc-1", title = "Sample", text = "متن نمونه" });
        Assert.Equal(HttpStatusCode.Created, add.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await _anonymous.GetAsync($"/api/v1/projects/{projectOne}/datasets")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await _anonymous.GetAsync($"/api/v1/projects/{projectOne}/datasets/{datasetId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await _anonymous.GetAsync("/api/v1/datasets/deleted")).StatusCode);

        foreach (var user in new[] { outsider, globalReviewer })
        {
            Assert.Equal(HttpStatusCode.Forbidden,
                (await user.Client.GetAsync($"/api/v1/projects/{projectOne}/datasets")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden,
                (await user.Client.GetAsync($"/api/v1/projects/{projectOne}/datasets/{datasetId}")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden,
                (await user.Client.GetAsync(
                    $"/api/v1/projects/{projectOne}/datasets/{datasetId}/activity")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden,
                (await user.Client.GetAsync(
                    $"/api/v1/projects/{projectOne}/datasets/{datasetId}/versions")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden,
                (await user.Client.GetAsync(
                    $"/api/v1/projects/{projectOne}/datasets/{datasetId}/versions/1")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden,
                (await user.Client.GetAsync(
                    $"/api/v1/projects/{projectOne}/datasets/{datasetId}/versions/1/documents")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden,
                (await user.Client.GetAsync(
                    $"/api/v1/projects/{projectOne}/datasets/{datasetId}/versions/1/documents/{Guid.NewGuid()}")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden,
                (await user.Client.GetAsync(
                    $"/api/v1/projects/{projectOne}/datasets/{datasetId}/versions/1/assets")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden,
                (await user.Client.GetAsync(
                    $"/api/v1/projects/{projectOne}/datasets/{datasetId}/versions/1/assets/{Guid.NewGuid()}/download")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden,
                (await user.Client.GetAsync(
                    $"/api/v1/projects/{projectOne}/datasets/{datasetId}/assets/{Guid.NewGuid()}")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden,
                (await user.Client.GetAsync("/api/v1/datasets/deleted")).StatusCode);
        }

        // Parent IDs must match at every level.
        Assert.Equal(HttpStatusCode.NotFound,
            (await owner.Client.GetAsync($"/api/v1/projects/{projectTwo}/datasets/{datasetId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await owner.Client.GetAsync($"/api/v1/projects/{projectTwo}/datasets/{datasetId}/versions/1")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await owner.Client.GetAsync(
                $"/api/v1/projects/{projectTwo}/datasets/{datasetId}/versions/1/documents")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await owner.Client.GetAsync($"/api/v1/projects/{projectOne}/datasets/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await owner.Client.GetAsync(
                $"/api/v1/projects/{projectOne}/datasets/{datasetId}/versions/99")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await owner.Client.GetAsync(
                $"/api/v1/projects/{projectOne}/datasets/{datasetId}/versions/1/documents/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await owner.Client.GetAsync(
                $"/api/v1/projects/{projectOne}/datasets/{datasetId}/versions/1/assets/{Guid.NewGuid()}/download")).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound,
            (await owner.Client.GetAsync("/api/v1/projects/not-a-guid/datasets")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await owner.Client.GetAsync($"/api/v1/projects/{Guid.Empty}/datasets")).StatusCode);
    }
}
