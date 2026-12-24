using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ZabanLab.Domain.Modules.Identity;
using ZabanLab.IntegrationTests.TestSupport;

namespace ZabanLab.IntegrationTests.Endpoints;

[Collection(PostgresCollection.Name)]
public sealed class DatasetContentEndpointTests
{
    private readonly PostgresApiFactory _factory;
    private readonly HttpClient _anonymous;

    public DatasetContentEndpointTests(PostgresApiFactory factory)
    {
        _factory = factory;
        _anonymous = factory.CreateClient();
    }

    private Task<DatasetApiUser> CreateUserAsync(string prefix, params string[]? roles) =>
        DatasetApiTestSupport.CreateUserAsync(_factory, _anonymous, prefix, roles);

    private static string Sha256Hex(byte[] bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private async Task<(Guid ProjectId, Guid DatasetId)> CreateDraftDatasetAsync(
        DatasetApiUser owner,
        string datasetName)
    {
        var projectId = await DatasetApiTestSupport.CreateProjectAsync(
            owner.Client,
            DatasetApiTestSupport.UniqueName("Content project"));
        var dataset = await DatasetApiTestSupport.CreateDatasetAsync(owner.Client, projectId, datasetName);
        return (projectId, dataset.GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Documents_BatchCrudPreservesTextAndUpdatesContentRevisionOnce()
    {
        var owner = await CreateUserAsync("documents-owner");
        var (projectId, datasetId) = await CreateDraftDatasetAsync(owner, "Document dataset");
        const string firstText = "این یک متن فارسی نمونه است.";
        const string secondText = "متن دوم با نیم‌فاصله و کاراکترهای ویژه ۱۲۳";

        var add = await owner.Client.PostAsJsonAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1/documents",
            new
            {
                documents = new object[]
                {
                    new { externalId = "tweet-0001", title = "Sample one", text = firstText },
                    new { externalId = "tweet-0002", title = "Sample two", text = secondText }
                }
            });

        Assert.Equal(HttpStatusCode.Created, add.StatusCode);
        Assert.NotNull(add.Headers.Location);
        var added = await add.ReadJsonAsync();
        Assert.Equal(2, added.GetProperty("addedCount").GetInt32());
        var documentIds = added.GetProperty("documentIds").EnumerateArray()
            .Select(value => value.GetGuid())
            .ToArray();
        Assert.Equal(2, documentIds.Length);
        var firstId = documentIds[0];

        var version = await owner.Client.GetAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1");
        var versionPayload = await version.ReadJsonAsync();
        Assert.Equal(2, versionPayload.GetProperty("contentRevision").GetInt32());
        Assert.Equal(2, versionPayload.GetProperty("documentCount").GetInt32());
        Assert.Equal(firstText.Length + secondText.Length,
            versionPayload.GetProperty("totalCharacterCount").GetInt64());

        var list = await owner.Client.GetAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1/documents?pageSize=20&search=tweet-0002");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var listPayload = await list.ReadJsonAsync();
        var summary = Assert.Single(listPayload.GetProperty("items").EnumerateArray());
        Assert.Equal("tweet-0002", summary.GetProperty("externalId").GetString());
        Assert.False(summary.TryGetProperty("text", out _));

        var getFirst = await owner.Client.GetAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1/documents/{firstId}");
        Assert.Equal(HttpStatusCode.OK, getFirst.StatusCode);
        var firstDocument = await getFirst.ReadJsonAsync();
        Assert.Equal(firstText, firstDocument.GetProperty("text").GetString());
        Assert.Equal(firstText.Length, firstDocument.GetProperty("characterCount").GetInt32());
        Assert.Equal(
            Sha256Hex(Encoding.UTF8.GetBytes(firstText)),
            firstDocument.GetProperty("textHash").GetString());

        // PUT with identical values still increments ContentRevision exactly once.
        var sameUpdate = await owner.Client.PutAsJsonAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1/documents/{firstId}",
            new { externalId = "tweet-0001", title = "Sample one", text = firstText });
        Assert.Equal(HttpStatusCode.OK, sameUpdate.StatusCode);
        var revisionAfterSame = (await (await owner.Client.GetAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1"))
            .ReadJsonAsync()).GetProperty("contentRevision").GetInt32();
        Assert.Equal(3, revisionAfterSame);

        const string updatedText = "این یک متن فارسی اصلاح‌شده است.";
        var update = await owner.Client.PutAsJsonAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1/documents/{firstId}",
            new { externalId = "tweet-0001", title = "Sample one (corrected)", text = updatedText });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        var updated = await update.ReadJsonAsync();
        Assert.Equal(updatedText, updated.GetProperty("text").GetString());
        Assert.Equal("Sample one (corrected)", updated.GetProperty("title").GetString());
        Assert.Equal(updatedText.Length, updated.GetProperty("characterCount").GetInt32());
        Assert.Equal(
            Sha256Hex(Encoding.UTF8.GetBytes(updatedText)),
            updated.GetProperty("textHash").GetString());
        Assert.Equal(4, (await (await owner.Client.GetAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1"))
            .ReadJsonAsync()).GetProperty("contentRevision").GetInt32());

        // Version metadata changes only increment when a stored value changes.
        await DatasetApiTestSupport.UpdateVersionMetadataAsync(owner.Client, projectId, datasetId, 1);
        Assert.Equal(5, (await (await owner.Client.GetAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1"))
            .ReadJsonAsync()).GetProperty("contentRevision").GetInt32());

        await DatasetApiTestSupport.UpdateVersionMetadataAsync(owner.Client, projectId, datasetId, 1);
        Assert.Equal(5, (await (await owner.Client.GetAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1"))
            .ReadJsonAsync()).GetProperty("contentRevision").GetInt32());

        var duplicateExternalId = await owner.Client.PutAsJsonAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1/documents/{firstId}",
            new { externalId = "tweet-0002", title = "Duplicate", text = updatedText });
        Assert.Equal(HttpStatusCode.Conflict, duplicateExternalId.StatusCode);

        var invalidText = await owner.Client.PutAsJsonAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1/documents/{firstId}",
            new { externalId = "tweet-0001", title = "Invalid", text = "   " });
        Assert.Equal(HttpStatusCode.BadRequest, invalidText.StatusCode);
        Assert.True((await invalidText.ReadJsonAsync()).GetProperty("error").GetProperty("details")
            .TryGetProperty("Text", out _));

        var secondId = documentIds[1];
        var delete = await owner.Client.DeleteAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1/documents/{secondId}");
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await owner.Client.GetAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1/documents/{secondId}"))
            .StatusCode);
        Assert.Equal(6, (await (await owner.Client.GetAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1"))
            .ReadJsonAsync()).GetProperty("contentRevision").GetInt32());

        var activity = await owner.Client.GetAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/activity?pageSize=100");
        var types = (await activity.ReadJsonAsync()).GetProperty("items").EnumerateArray()
            .Select(item => item.GetProperty("type").GetString())
            .ToArray();
        Assert.Contains("DocumentsAdded", types);
        Assert.Contains("DocumentUpdated", types);
        Assert.Contains("DocumentRemoved", types);
        Assert.Contains("VersionMetadataUpdated", types);

        var emptyBatch = await DatasetApiTestSupport.AddDocumentsAsync(owner.Client, projectId, datasetId, 1);
        Assert.Equal(HttpStatusCode.BadRequest, emptyBatch.StatusCode);

        var duplicateBatch = await DatasetApiTestSupport.AddDocumentsAsync(
            owner.Client,
            projectId,
            datasetId,
            1,
            new { externalId = "dup-batch", title = "One", text = "one" },
            new { externalId = "dup-batch", title = "Two", text = "two" });
        Assert.Equal(HttpStatusCode.Conflict, duplicateBatch.StatusCode);
    }

    [Fact]
    public async Task ValidateAndPublish_EnforcesLatestPassedRunAndPublishedImmutability()
    {
        var owner = await CreateUserAsync("publish-owner");
        var (projectId, datasetId) = await CreateDraftDatasetAsync(owner, "Publish dataset");

        var failedValidation = await DatasetApiTestSupport.ValidateAsync(owner.Client, projectId, datasetId, 1);
        Assert.Equal(1, failedValidation.GetProperty("runNumber").GetInt32());
        Assert.Equal("Failed", failedValidation.GetProperty("status").GetString());
        Assert.Equal(1, failedValidation.GetProperty("contentRevision").GetInt32());
        Assert.True(failedValidation.GetProperty("errorCount").GetInt32() > 0);
        Assert.Contains(
            failedValidation.GetProperty("issues").EnumerateArray(),
            issue => issue.GetProperty("code").GetString() == "documents.empty");

        var publishBeforeValidation = await owner.Client.PostAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1/publish",
            null);
        Assert.Equal(HttpStatusCode.Conflict, publishBeforeValidation.StatusCode);

        await DatasetApiTestSupport.UpdateVersionMetadataAsync(owner.Client, projectId, datasetId, 1);
        var add = await DatasetApiTestSupport.AddDocumentsAsync(
            owner.Client,
            projectId,
            datasetId,
            1,
            new { externalId = "doc-1", title = "Sample", text = "متن آماده برای انتشار" });
        Assert.Equal(HttpStatusCode.Created, add.StatusCode);
        var documentId = (await add.ReadJsonAsync()).GetProperty("documentIds")[0].GetGuid();

        var passedValidation = await DatasetApiTestSupport.ValidateAsync(owner.Client, projectId, datasetId, 1);
        Assert.Equal(2, passedValidation.GetProperty("runNumber").GetInt32());
        Assert.Equal("Passed", passedValidation.GetProperty("status").GetString());
        Assert.Equal(3, passedValidation.GetProperty("contentRevision").GetInt32());
        Assert.Equal(0, passedValidation.GetProperty("errorCount").GetInt32());
        Assert.Equal(1, passedValidation.GetProperty("documentCount").GetInt32());

        var runs = await owner.Client.GetAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1/validation-runs");
        Assert.Equal(HttpStatusCode.OK, runs.StatusCode);
        var runsPayload = await runs.ReadJsonAsync();
        Assert.Equal(2, runsPayload.GetProperty("totalCount").GetInt32());
        Assert.Equal(2, runsPayload.GetProperty("items")[0].GetProperty("runNumber").GetInt32());

        var runId = passedValidation.GetProperty("id").GetGuid();
        var runById = await owner.Client.GetAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1/validation-runs/{runId}");
        Assert.Equal(HttpStatusCode.OK, runById.StatusCode);
        Assert.Equal("Passed", (await runById.ReadJsonAsync()).GetProperty("status").GetString());

        var published = await DatasetApiTestSupport.PublishAsync(owner.Client, projectId, datasetId, 1);
        Assert.Equal("Published", published.GetProperty("status").GetString());
        Assert.Equal(3, published.GetProperty("contentRevision").GetInt32());
        Assert.Equal(JsonValueKind.String, published.GetProperty("publishedAtUtc").ValueKind);
        Assert.Equal(owner.UserId, published.GetProperty("publishedByUserId").GetGuid());

        var dataset = await (await owner.Client.GetAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}"))
            .ReadJsonAsync();
        Assert.Equal("Active", dataset.GetProperty("status").GetString());
        Assert.Equal(1, dataset.GetProperty("latestPublishedVersionNumber").GetInt32());
        Assert.Equal(JsonValueKind.Null, dataset.GetProperty("draftVersionNumber").ValueKind);

        // Published and Discarded versions are immutable.
        var updateVersion = await owner.Client.PutAsJsonAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1",
            new
            {
                description = "Attempt",
                source = "Source",
                license = "CC-BY-4.0",
                sourceUrl = "https://example.org/source",
                citation = "Citation"
            });
        Assert.Equal(HttpStatusCode.Conflict, updateVersion.StatusCode);

        var updateDocument = await owner.Client.PutAsJsonAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1/documents/{documentId}",
            new { externalId = "doc-1", title = "Attempt", text = "changed text" });
        Assert.Equal(HttpStatusCode.Conflict, updateDocument.StatusCode);

        var deleteDocument = await owner.Client.DeleteAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1/documents/{documentId}");
        Assert.Equal(HttpStatusCode.Conflict, deleteDocument.StatusCode);

        var addDocument = await DatasetApiTestSupport.AddDocumentsAsync(
            owner.Client,
            projectId,
            datasetId,
            1,
            new { externalId = "doc-2", title = "Attempt", text = "new text" });
        Assert.Equal(HttpStatusCode.Conflict, addDocument.StatusCode);

        var validatePublished = await owner.Client.PostAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1/validate",
            null);
        Assert.Equal(HttpStatusCode.Conflict, validatePublished.StatusCode);

        var discardPublished = await owner.Client.PostAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1/discard",
            null);
        Assert.Equal(HttpStatusCode.Conflict, discardPublished.StatusCode);

        var republish = await owner.Client.PostAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1/publish",
            null);
        Assert.Equal(HttpStatusCode.Conflict, republish.StatusCode);

        var uploadPublished = await DatasetApiTestSupport.UploadAssetAsync(
            owner.Client,
            projectId,
            datasetId,
            1,
            "CorpusFile",
            "corpus.csv",
            Encoding.UTF8.GetBytes("id,text\n1,data\n"));
        Assert.Equal(HttpStatusCode.Conflict, uploadPublished.StatusCode);

        // A content change makes an earlier validation run stale.
        var stale = await DatasetApiTestSupport.CreateDatasetAsync(
            owner.Client,
            projectId,
            "Stale validation dataset");
        var staleId = stale.GetProperty("id").GetGuid();
        await DatasetApiTestSupport.UpdateVersionMetadataAsync(owner.Client, projectId, staleId, 1);
        var staleAdd = await DatasetApiTestSupport.AddDocumentsAsync(
            owner.Client,
            projectId,
            staleId,
            1,
            new { externalId = "doc-1", title = "Sample", text = "متن اولیه" });
        var staleDocumentId = (await staleAdd.ReadJsonAsync()).GetProperty("documentIds")[0].GetGuid();
        await DatasetApiTestSupport.ValidateAsync(owner.Client, projectId, staleId, 1);

        var unchangedPut = await owner.Client.PutAsJsonAsync(
            $"/api/v1/projects/{projectId}/datasets/{staleId}/versions/1/documents/{staleDocumentId}",
            new { externalId = "doc-1", title = "Sample", text = "متن اولیه" });
        Assert.Equal(HttpStatusCode.OK, unchangedPut.StatusCode);

        var publishStale = await owner.Client.PostAsync(
            $"/api/v1/projects/{projectId}/datasets/{staleId}/versions/1/publish",
            null);
        Assert.Equal(HttpStatusCode.Conflict, publishStale.StatusCode);

        await DatasetApiTestSupport.ValidateAsync(owner.Client, projectId, staleId, 1);
        var publishFresh = await DatasetApiTestSupport.PublishAsync(owner.Client, projectId, staleId, 1);
        Assert.Equal("Published", publishFresh.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Assets_UploadDownloadDelete_StreamBytesWithSafeHeadersAndShortRoutes()
    {
        var owner = await CreateUserAsync("assets-owner");
        var (projectId, datasetId) = await CreateDraftDatasetAsync(owner, "Asset dataset");
        var bytes = Encoding.UTF8.GetBytes("id,text\n1,سلام دنیا\n");
        var hash = Sha256Hex(bytes);

        var upload = await DatasetApiTestSupport.UploadAssetAsync(
            owner.Client,
            projectId,
            datasetId,
            1,
            "CorpusFile",
            "corpus.csv",
            bytes,
            clientContentType: "text/plain");

        Assert.Equal(HttpStatusCode.Created, upload.StatusCode);
        Assert.NotNull(upload.Headers.Location);
        var asset = await upload.ReadJsonAsync();
        var assetId = asset.GetProperty("id").GetGuid();
        Assert.Equal("CorpusFile", asset.GetProperty("assetType").GetString());
        Assert.Equal("corpus.csv", asset.GetProperty("fileName").GetString());
        Assert.Equal("text/csv; charset=utf-8", asset.GetProperty("contentType").GetString());
        Assert.Equal(bytes.Length, asset.GetProperty("sizeBytes").GetInt64());
        Assert.Equal(hash, asset.GetProperty("sha256Hash").GetString());
        Assert.Equal("local", asset.GetProperty("storageProvider").GetString());
        Assert.False(asset.TryGetProperty("storageKey", out _));

        var version = await (await owner.Client.GetAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1"))
            .ReadJsonAsync();
        Assert.Equal(2, version.GetProperty("contentRevision").GetInt32());
        Assert.Equal(1, version.GetProperty("assetCount").GetInt32());

        var list = await owner.Client.GetAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1/assets");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Equal(1, (await list.ReadJsonAsync()).GetProperty("totalCount").GetInt32());

        var versionedMetadata = await owner.Client.GetAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1/assets/{assetId}");
        Assert.Equal(HttpStatusCode.OK, versionedMetadata.StatusCode);
        Assert.False((await versionedMetadata.ReadJsonAsync()).TryGetProperty("storageKey", out _));

        var shortMetadata = await owner.Client.GetAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/assets/{assetId}");
        Assert.Equal(HttpStatusCode.OK, shortMetadata.StatusCode);
        Assert.Equal(assetId, (await shortMetadata.ReadJsonAsync()).GetProperty("id").GetGuid());

        foreach (var downloadUrl in new[]
                 {
                     $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1/assets/{assetId}/download",
                     $"/api/v1/projects/{projectId}/datasets/{datasetId}/assets/{assetId}/download"
                 })
        {
            var download = await owner.Client.GetAsync(downloadUrl);
            Assert.Equal(HttpStatusCode.OK, download.StatusCode);
            Assert.Equal(bytes, await download.Content.ReadAsByteArrayAsync());
            Assert.Equal("text/csv; charset=utf-8", download.Content.Headers.ContentType?.ToString());
            Assert.Equal(bytes.Length, download.Content.Headers.ContentLength);
            Assert.Equal("nosniff", download.Headers.GetValues("X-Content-Type-Options").Single());
            var cacheControl = download.Headers.GetValues("Cache-Control").Single();
            Assert.Contains("private", cacheControl);
            Assert.Contains("no-store", cacheControl);
            var disposition = download.Content.Headers.ContentDisposition;
            Assert.NotNull(disposition);
            Assert.Equal("attachment", disposition.DispositionType);
            Assert.Equal("corpus.csv", disposition.FileName?.Trim('"'));
            Assert.DoesNotContain("assets/", download.Headers.ToString());
        }

        // Non-ASCII display names use the RFC 5987 filename* parameter.
        var unicodeBytes = Encoding.UTF8.GetBytes("توضیحات مجموعه داده");
        var unicodeUpload = await DatasetApiTestSupport.UploadAssetAsync(
            owner.Client,
            projectId,
            datasetId,
            1,
            "Documentation",
            "توضیحات.txt",
            unicodeBytes);
        Assert.Equal(HttpStatusCode.Created, unicodeUpload.StatusCode);
        var unicodeAsset = await unicodeUpload.ReadJsonAsync();
        Assert.Equal("توضیحات.txt", unicodeAsset.GetProperty("fileName").GetString());
        var unicodeDownload = await owner.Client.GetAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1/assets/{unicodeAsset.GetProperty("id").GetGuid()}/download");
        Assert.Equal(HttpStatusCode.OK, unicodeDownload.StatusCode);
        Assert.Contains(
            "filename*",
            unicodeDownload.Content.Headers.ContentDisposition?.ToString(),
            StringComparison.OrdinalIgnoreCase);
        Assert.Equal(unicodeBytes, await unicodeDownload.Content.ReadAsByteArrayAsync());

        var delete = await owner.Client.DeleteAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1/assets/{assetId}");
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await owner.Client.GetAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1/assets/{assetId}"))
            .StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await owner.Client.GetAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}/assets/{assetId}/download"))
            .StatusCode);
        Assert.Equal(4, (await (await owner.Client.GetAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1"))
            .ReadJsonAsync()).GetProperty("contentRevision").GetInt32());

        var thirdUpload = await DatasetApiTestSupport.UploadAssetAsync(
            owner.Client,
            projectId,
            datasetId,
            1,
            "CorpusFile",
            "second.csv",
            Encoding.UTF8.GetBytes("id,text\n2,data\n"));
        Assert.Equal(HttpStatusCode.Created, thirdUpload.StatusCode);
        var thirdId = (await thirdUpload.ReadJsonAsync()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent,
            (await owner.Client.DeleteAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}/assets/{thirdId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await owner.Client.GetAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}/assets/{thirdId}")).StatusCode);

        // Invalid uploads.
        var notMultipart = await owner.Client.PostAsJsonAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1/assets",
            new { assetType = "CorpusFile" });
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, notMultipart.StatusCode);

        using (var noFile = new MultipartFormDataContent())
        {
            noFile.Add(new StringContent("CorpusFile"), "assetType");
            var response = await owner.Client.PostAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1/assets",
                noFile);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        using (var twoFiles = new MultipartFormDataContent())
        {
            twoFiles.Add(new StringContent("CorpusFile"), "assetType");
            twoFiles.Add(new ByteArrayContent(Encoding.UTF8.GetBytes("a,b\n")), "file", "one.csv");
            twoFiles.Add(new ByteArrayContent(Encoding.UTF8.GetBytes("c,d\n")), "file", "two.csv");
            var response = await owner.Client.PostAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1/assets",
                twoFiles);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        var badType = await DatasetApiTestSupport.UploadAssetAsync(
            owner.Client,
            projectId,
            datasetId,
            1,
            "NotAnAssetType",
            "corpus.csv",
            bytes);
        Assert.Equal(HttpStatusCode.BadRequest, badType.StatusCode);
        Assert.True((await badType.ReadJsonAsync()).GetProperty("error").GetProperty("details")
            .TryGetProperty("AssetType", out _));

        var invalidUtf8 = await DatasetApiTestSupport.UploadAssetAsync(
            owner.Client,
            projectId,
            datasetId,
            1,
            "CorpusFile",
            "bad.txt",
            [0xFF, 0xFE, 0xFD]);
        Assert.Equal(HttpStatusCode.BadRequest, invalidUtf8.StatusCode);
        Assert.True((await invalidUtf8.ReadJsonAsync()).GetProperty("error").GetProperty("details")
            .TryGetProperty("File", out _));

        var forbiddenExtension = await DatasetApiTestSupport.UploadAssetAsync(
            owner.Client,
            projectId,
            datasetId,
            1,
            "CorpusFile",
            "payload.exe",
            Encoding.UTF8.GetBytes("MZ"));
        Assert.Equal(HttpStatusCode.BadRequest, forbiddenExtension.StatusCode);

        var invalidJsonSignature = await DatasetApiTestSupport.UploadAssetAsync(
            owner.Client,
            projectId,
            datasetId,
            1,
            "CorpusFile",
            "bad.json",
            Encoding.UTF8.GetBytes("not json"));
        Assert.Equal(HttpStatusCode.BadRequest, invalidJsonSignature.StatusCode);

        // Assets must belong to the parent dataset and version.
        var otherDataset = await DatasetApiTestSupport.CreateDatasetAsync(
            owner.Client,
            projectId,
            "Other asset dataset");
        var otherDatasetId = otherDataset.GetProperty("id").GetGuid();
        var unicodeAssetId = unicodeAsset.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NotFound,
            (await owner.Client.GetAsync(
                $"/api/v1/projects/{projectId}/datasets/{otherDatasetId}/versions/1/assets/{unicodeAssetId}/download"))
            .StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await owner.Client.GetAsync(
                $"/api/v1/projects/{projectId}/datasets/{otherDatasetId}/assets/{unicodeAssetId}/download"))
            .StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await DatasetApiTestSupport.UploadAssetAsync(
                owner.Client,
                projectId,
                Guid.NewGuid(),
                1,
                "CorpusFile",
                "corpus.csv",
                bytes)).StatusCode);
    }

    [Fact]
    public async Task Versions_CreateReadDiscardInheritAndVisibility()
    {
        var owner = await CreateUserAsync("versions-owner");
        var reviewer = await CreateUserAsync("versions-reviewer", RoleNames.Reviewer);
        var viewer = await CreateUserAsync("versions-viewer");
        var projectId = await DatasetApiTestSupport.CreateProjectAsync(
            owner.Client,
            DatasetApiTestSupport.UniqueName("Versions project"));
        await DatasetApiTestSupport.AddMemberAsync(owner.Client, projectId, reviewer.UserId, "Reviewer");
        await DatasetApiTestSupport.AddMemberAsync(owner.Client, projectId, viewer.UserId, "Viewer");

        var dataset = await DatasetApiTestSupport.CreateDatasetAsync(owner.Client, projectId, "Versioned dataset");
        var datasetId = dataset.GetProperty("id").GetGuid();
        await DatasetApiTestSupport.UpdateVersionMetadataAsync(owner.Client, projectId, datasetId, 1);
        var add = await DatasetApiTestSupport.AddDocumentsAsync(
            owner.Client,
            projectId,
            datasetId,
            1,
            new { externalId = "doc-1", title = "Sample", text = "متن نسخه اول" });
        Assert.Equal(HttpStatusCode.Created, add.StatusCode);
        await DatasetApiTestSupport.ValidateAsync(owner.Client, projectId, datasetId, 1);
        await DatasetApiTestSupport.PublishAsync(owner.Client, projectId, datasetId, 1);

        var versionsUrl = $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions";
        var initialList = await owner.Client.GetAsync(versionsUrl);
        Assert.Equal(HttpStatusCode.OK, initialList.StatusCode);
        Assert.Equal(1, (await initialList.ReadJsonAsync()).GetProperty("totalCount").GetInt32());

        var createSecond = await owner.Client.PostAsJsonAsync(versionsUrl, new
        {
            description = "Version two",
            source = "Second source",
            license = "MIT",
            sourceUrl = "https://example.org/v2",
            citation = "Citation v2"
        });
        Assert.Equal(HttpStatusCode.Created, createSecond.StatusCode);
        Assert.EndsWith("/versions/2", createSecond.Headers.Location?.ToString());
        var second = await createSecond.ReadJsonAsync();
        Assert.Equal(2, second.GetProperty("versionNumber").GetInt32());
        Assert.Equal("Draft", second.GetProperty("status").GetString());
        Assert.Equal(1, second.GetProperty("contentRevision").GetInt32());
        Assert.Equal("Version two", second.GetProperty("description").GetString());

        var getSecond = await owner.Client.GetAsync($"{versionsUrl}/2");
        Assert.Equal(HttpStatusCode.OK, getSecond.StatusCode);
        Assert.Equal("Draft", (await getSecond.ReadJsonAsync()).GetProperty("status").GetString());

        var draftList = await owner.Client.GetAsync($"{versionsUrl}?status=Draft");
        Assert.Equal(1, (await draftList.ReadJsonAsync()).GetProperty("totalCount").GetInt32());

        var secondDraft = await owner.Client.PostAsJsonAsync(versionsUrl, new { description = "Not allowed" });
        Assert.Equal(HttpStatusCode.Conflict, secondDraft.StatusCode);

        var discard = await owner.Client.PostAsync($"{versionsUrl}/2/discard", null);
        Assert.Equal(HttpStatusCode.OK, discard.StatusCode);
        Assert.Equal("Discarded", (await discard.ReadJsonAsync()).GetProperty("status").GetString());

        var updateDiscarded = await owner.Client.PutAsJsonAsync($"{versionsUrl}/2", new
        {
            description = "Attempt",
            source = "Source",
            license = "MIT",
            sourceUrl = "https://example.org/v2",
            citation = "Citation v2"
        });
        Assert.Equal(HttpStatusCode.Conflict, updateDiscarded.StatusCode);

        var discardAgain = await owner.Client.PostAsync($"{versionsUrl}/2/discard", null);
        Assert.Equal(HttpStatusCode.Conflict, discardAgain.StatusCode);

        // Reviewers can read Discarded history; Viewers cannot see it even in lists.
        var reviewerDiscarded = await reviewer.Client.GetAsync($"{versionsUrl}/2");
        Assert.Equal(HttpStatusCode.OK, reviewerDiscarded.StatusCode);
        Assert.Equal("Discarded", (await reviewerDiscarded.ReadJsonAsync()).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Forbidden,
            (await viewer.Client.GetAsync($"{versionsUrl}/2")).StatusCode);
        var reviewerList = await reviewer.Client.GetAsync(versionsUrl);
        Assert.Equal(2, (await reviewerList.ReadJsonAsync()).GetProperty("totalCount").GetInt32());
        var viewerList = await viewer.Client.GetAsync(versionsUrl);
        Assert.Equal(1, (await viewerList.ReadJsonAsync()).GetProperty("totalCount").GetInt32());

        // Version numbers are never reused, and omitted metadata inherits from Published version 1.
        var createThird = await owner.Client.PostAsJsonAsync(versionsUrl, new { });
        Assert.Equal(HttpStatusCode.Created, createThird.StatusCode);
        var third = await createThird.ReadJsonAsync();
        Assert.Equal(3, third.GetProperty("versionNumber").GetInt32());
        Assert.Equal("Draft", third.GetProperty("status").GetString());
        Assert.Equal("Curated release", third.GetProperty("description").GetString());
        Assert.Equal("Public posts collected for research", third.GetProperty("source").GetString());
        Assert.Equal("CC-BY-4.0", third.GetProperty("license").GetString());

        var datasetPayload = await (await owner.Client.GetAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}"))
            .ReadJsonAsync();
        Assert.Equal(1, datasetPayload.GetProperty("latestPublishedVersionNumber").GetInt32());
        Assert.Equal(3, datasetPayload.GetProperty("draftVersionNumber").GetInt32());

        var activity = await owner.Client.GetAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/activity?pageSize=100");
        var types = (await activity.ReadJsonAsync()).GetProperty("items").EnumerateArray()
            .Select(item => item.GetProperty("type").GetString() ?? string.Empty)
            .ToArray();
        Assert.Contains("VersionPublished", types);
        Assert.Contains("VersionCreated", types);
        Assert.Contains("VersionDiscarded", types);
    }

    [Fact]
    public async Task AuthorizationMatrix_CoversAllProjectRolesAndGuessedIds()
    {
        var owner = await CreateUserAsync("matrix-owner");
        var collaborator = await CreateUserAsync("matrix-collaborator");
        var reviewer = await CreateUserAsync("matrix-reviewer", RoleNames.Reviewer);
        var viewer = await CreateUserAsync("matrix-viewer");
        var outsider = await CreateUserAsync("matrix-outsider");
        var globalReviewer = await CreateUserAsync("matrix-global-reviewer", RoleNames.Reviewer);
        var admin = await CreateUserAsync("matrix-admin", RoleNames.Administrator);

        var projectId = await DatasetApiTestSupport.CreateProjectAsync(
            owner.Client,
            DatasetApiTestSupport.UniqueName("Authorization matrix project"));
        await DatasetApiTestSupport.AddMemberAsync(owner.Client, projectId, collaborator.UserId, "Collaborator");
        await DatasetApiTestSupport.AddMemberAsync(owner.Client, projectId, reviewer.UserId, "Reviewer");
        await DatasetApiTestSupport.AddMemberAsync(owner.Client, projectId, viewer.UserId, "Viewer");

        var dataset = await DatasetApiTestSupport.CreateDatasetAsync(owner.Client, projectId, "Matrix dataset");
        var datasetId = dataset.GetProperty("id").GetGuid();
        var documentsUrl = $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1/documents";
        var assetsUrl = $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1/assets";

        await DatasetApiTestSupport.UpdateVersionMetadataAsync(owner.Client, projectId, datasetId, 1);
        var addOwnerDoc = await DatasetApiTestSupport.AddDocumentsAsync(
            owner.Client,
            projectId,
            datasetId,
            1,
            new { externalId = "owner-doc", title = "Owner", text = "متن مالک مجموعه" });
        Assert.Equal(HttpStatusCode.Created, addOwnerDoc.StatusCode);
        var ownerDocId = (await addOwnerDoc.ReadJsonAsync()).GetProperty("documentIds")[0].GetGuid();

        var ownerUpload = await DatasetApiTestSupport.UploadAssetAsync(
            owner.Client,
            projectId,
            datasetId,
            1,
            "CorpusFile",
            "owner.csv",
            Encoding.UTF8.GetBytes("id,text\n1,owner\n"));
        Assert.Equal(HttpStatusCode.Created, ownerUpload.StatusCode);
        var ownerAssetId = (await ownerUpload.ReadJsonAsync()).GetProperty("id").GetGuid();

        // Collaborator can edit Draft content and metadata, but cannot publish or manage lifecycle.
        Assert.Equal(HttpStatusCode.OK,
            (await collaborator.Client.PutAsJsonAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}",
                new { name = "Matrix dataset", description = "Collaborator edit", languageCode = "fa" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await collaborator.Client.PutAsJsonAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1",
                new
                {
                    description = "Collaborator metadata",
                    source = "Public posts collected for research",
                    license = "CC-BY-4.0",
                    sourceUrl = "https://example.org/source",
                    citation = "Example Research Group (2026)"
                })).StatusCode);
        var addCollaboratorDoc = await collaborator.Client.PostAsJsonAsync(
            documentsUrl,
            new
            {
                documents = new[]
                {
                    new { externalId = "collab-doc", title = "Collaborator", text = "متن همکار پروژه" }
                }
            });
        Assert.Equal(HttpStatusCode.Created, addCollaboratorDoc.StatusCode);
        var collaboratorDocId = (await addCollaboratorDoc.ReadJsonAsync()).GetProperty("documentIds")[0].GetGuid();
        var collaboratorUpload = await DatasetApiTestSupport.UploadAssetAsync(
            collaborator.Client,
            projectId,
            datasetId,
            1,
            "MetadataFile",
            "metadata.json",
            Encoding.UTF8.GetBytes("{\"source\":\"test\"}"));
        Assert.Equal(HttpStatusCode.Created, collaboratorUpload.StatusCode);
        var collaboratorAssetId = (await collaboratorUpload.ReadJsonAsync()).GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.Forbidden,
            (await collaborator.Client.PostAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1/publish", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await collaborator.Client.PostAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}/archive", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await collaborator.Client.DeleteAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}")).StatusCode);

        var validation = await DatasetApiTestSupport.ValidateAsync(collaborator.Client, projectId, datasetId, 1);
        Assert.Equal("Passed", validation.GetProperty("status").GetString());
        Assert.Equal(0, validation.GetProperty("errorCount").GetInt32());
        var validationRunId = validation.GetProperty("id").GetGuid();

        // Reviewers are read-only and can read Draft content, reports and assets.
        Assert.Equal(HttpStatusCode.Forbidden,
            (await reviewer.Client.PostAsJsonAsync(
                $"/api/v1/projects/{projectId}/datasets",
                new { name = "Reviewer dataset", description = (string?)null, languageCode = "fa" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await reviewer.Client.PutAsJsonAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}",
                new { name = "Matrix dataset", description = "Reviewer edit", languageCode = "fa" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await reviewer.Client.PostAsJsonAsync(
                documentsUrl,
                new { documents = new[] { new { externalId = "r", title = "R", text = "reviewer" } } })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await DatasetApiTestSupport.UploadAssetAsync(
                reviewer.Client,
                projectId,
                datasetId,
                1,
                "CorpusFile",
                "reviewer.csv",
                Encoding.UTF8.GetBytes("a,b\n"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await reviewer.Client.PostAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1/validate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await reviewer.Client.PostAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1/publish", null)).StatusCode);

        Assert.Equal(HttpStatusCode.OK,
            (await reviewer.Client.GetAsync($"/api/v1/projects/{projectId}/datasets/{datasetId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await reviewer.Client.GetAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await reviewer.Client.GetAsync(documentsUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await reviewer.Client.GetAsync($"{documentsUrl}/{ownerDocId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await reviewer.Client.GetAsync(assetsUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await reviewer.Client.GetAsync(
                $"{assetsUrl}/{ownerAssetId}/download")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await reviewer.Client.GetAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1/validation-runs")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await reviewer.Client.GetAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1/validation-runs/{validationRunId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await reviewer.Client.GetAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}/activity")).StatusCode);

        // Viewers see dataset metadata and Published content only.
        Assert.Equal(HttpStatusCode.OK,
            (await viewer.Client.GetAsync($"/api/v1/projects/{projectId}/datasets/{datasetId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await viewer.Client.GetAsync($"/api/v1/projects/{projectId}/datasets")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await viewer.Client.GetAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}/activity")).StatusCode);
        var viewerVersions = await viewer.Client.GetAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions");
        Assert.Equal(HttpStatusCode.OK, viewerVersions.StatusCode);
        Assert.Equal(0, (await viewerVersions.ReadJsonAsync()).GetProperty("totalCount").GetInt32());
        Assert.Equal(HttpStatusCode.Forbidden,
            (await viewer.Client.GetAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await viewer.Client.GetAsync(documentsUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await viewer.Client.GetAsync($"{documentsUrl}/{ownerDocId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await viewer.Client.GetAsync(assetsUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await viewer.Client.GetAsync($"{assetsUrl}/{ownerAssetId}/download")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await viewer.Client.GetAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1/validation-runs")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await viewer.Client.PostAsJsonAsync(
                documentsUrl,
                new { documents = new[] { new { externalId = "v", title = "V", text = "viewer" } } })).StatusCode);

        // Global Reviewer without membership and non-member Researcher have no dataset access.
        foreach (var denied in new[] { outsider, globalReviewer })
        {
            Assert.Equal(HttpStatusCode.Forbidden,
                (await denied.Client.GetAsync($"/api/v1/projects/{projectId}/datasets/{datasetId}")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden,
                (await denied.Client.GetAsync(documentsUrl)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden,
                (await denied.Client.GetAsync($"{documentsUrl}/{ownerDocId}")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden,
                (await denied.Client.GetAsync($"{assetsUrl}/{ownerAssetId}")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden,
                (await denied.Client.GetAsync($"{assetsUrl}/{ownerAssetId}/download")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden,
                (await denied.Client.GetAsync(
                    $"/api/v1/projects/{projectId}/datasets/{datasetId}/assets/{ownerAssetId}/download")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden,
                (await denied.Client.GetAsync(
                    $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1/validation-runs/{validationRunId}")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden,
                (await denied.Client.PostAsJsonAsync(
                    documentsUrl,
                    new { documents = new[] { new { externalId = "x", title = "X", text = "denied" } } })).StatusCode);
        }

        // Administrators have full access without project membership.
        var adminDataset = await owner.Client.PostAsJsonAsync(
            $"/api/v1/projects/{projectId}/datasets",
            new { name = "Admin accessible dataset", description = (string?)null, languageCode = "fa" });
        Assert.Equal(HttpStatusCode.Created, adminDataset.StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await admin.Client.GetAsync($"/api/v1/projects/{projectId}/datasets/{datasetId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await admin.Client.GetAsync($"{docsUrl(projectId, datasetId)}/{ownerDocId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await admin.Client.GetAsync($"{assetsUrl}/{ownerAssetId}/download")).StatusCode);
        var adminCreate = await admin.Client.PostAsJsonAsync(
            $"/api/v1/projects/{projectId}/datasets",
            new { name = "Created by admin", description = (string?)null, languageCode = "fa" });
        Assert.Equal(HttpStatusCode.Created, adminCreate.StatusCode);
        var adminDatasetId = (await adminCreate.ReadJsonAsync()).GetProperty("id").GetGuid();
        var adminUpdate = await admin.Client.PutAsJsonAsync(
            $"/api/v1/projects/{projectId}/datasets/{adminDatasetId}",
            new { name = "Updated by admin", description = "Admin edit", languageCode = "fa" });
        Assert.Equal(HttpStatusCode.OK, adminUpdate.StatusCode);

        // Owner publishes, then Viewers can read Published content.
        var published = await DatasetApiTestSupport.PublishAsync(owner.Client, projectId, datasetId, 1);
        Assert.Equal("Published", published.GetProperty("status").GetString());

        var viewerPublished = await viewer.Client.GetAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1");
        Assert.Equal(HttpStatusCode.OK, viewerPublished.StatusCode);
        Assert.Equal("Published", (await viewerPublished.ReadJsonAsync()).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.OK,
            (await viewer.Client.GetAsync(documentsUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await viewer.Client.GetAsync($"{documentsUrl}/{collaboratorDocId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await viewer.Client.GetAsync(assetsUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await viewer.Client.GetAsync($"{assetsUrl}/{collaboratorAssetId}/download")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await viewer.Client.GetAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1/validation-runs/{validationRunId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await viewer.Client.PostAsJsonAsync(
                documentsUrl,
                new { documents = new[] { new { externalId = "v2", title = "V", text = "viewer" } } })).StatusCode);

        // Soft delete and administrator audit.
        Assert.Equal(HttpStatusCode.NoContent,
            (await owner.Client.DeleteAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await owner.Client.GetAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}?includeDeleted=true")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await collaborator.Client.GetAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}?includeDeleted=true")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await reviewer.Client.GetAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}?includeDeleted=true")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await viewer.Client.GetAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}?includeDeleted=true")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await outsider.Client.GetAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}?includeDeleted=true")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await admin.Client.GetAsync(
                $"/api/v1/projects/{projectId}/datasets/{datasetId}?includeDeleted=true")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await admin.Client.GetAsync(
                $"{assetsUrl}/{ownerAssetId}/download?includeDeleted=true")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await admin.Client.GetAsync("/api/v1/datasets/deleted?pageSize=100")).StatusCode);
    }

    private static string docsUrl(Guid projectId, Guid datasetId) =>
        $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/1/documents";
}
