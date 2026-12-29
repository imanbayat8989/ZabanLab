using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Domain.Modules.Identity;
using ZabanLab.Domain.Modules.Projects;
using ZabanLab.IntegrationTests.TestSupport;

namespace ZabanLab.IntegrationTests.Endpoints;

[Collection(PostgresCollection.Name)]
public sealed class AnalysisRunEndpointTests : IClassFixture<AnalysisPostgresApiFactory>, IDisposable
{
    private readonly AnalysisPostgresApiFactory _factory;
    private readonly HttpClient _anonymous;

    public AnalysisRunEndpointTests(AnalysisPostgresApiFactory factory)
    {
        _factory = factory;
        _factory.Client.Reset();
        _anonymous = factory.CreateClient();
    }

    public void Dispose()
    {
        _anonymous.Dispose();
    }

    private static object DefaultRunBody() => new
    {
        analysisType = "TextPreprocessing",
        options = new { digitPolicy = "preserve", whitespaceMode = "collapse" }
    };

    [Fact]
    public async Task CreateAnalysis_Returns202LocationAndWorkerCompletesWithPaginatedResults()
    {
        var owner = await DatasetApiTestSupport.CreateUserAsync(_factory, _anonymous, "analysis-owner");
        var published = await AnalysisApiTestSupport.CreatePublishedDatasetAsync(
            owner,
            "متن اول برای تحلیل زبانی",
            "متن دوم برای تحلیل زبانی",
            "متن سوم برای تحلیل زبانی");
        var path = AnalysisApiTestSupport.RunsPath(published.ProjectId, published.DatasetId, 1);

        var createResponse = await owner.Client.PostAsJsonAsync(path, new
        {
            analysisType = "TextPreprocessing",
            options = new { digitPolicy = "persian", whitespaceMode = "collapse" }
        });

        Assert.Equal(HttpStatusCode.Accepted, createResponse.StatusCode);
        var created = await createResponse.ReadJsonAsync();
        var runId = created.GetProperty("id").GetGuid();

        Assert.Contains($"/analysis-runs/{runId}", createResponse.Headers.Location!.ToString(), StringComparison.Ordinal);
        Assert.Equal("Pending", created.GetProperty("status").GetString());
        Assert.Equal("TextPreprocessing", created.GetProperty("analysisType").GetString());
        Assert.Equal(published.ProjectId, created.GetProperty("projectId").GetGuid());
        Assert.Equal(published.DatasetId, created.GetProperty("datasetId").GetGuid());
        Assert.Equal(published.VersionId, created.GetProperty("datasetVersionId").GetGuid());
        Assert.Equal(1, created.GetProperty("datasetVersionNumber").GetInt32());
        Assert.Equal(3, created.GetProperty("inputCount").GetInt32());
        Assert.Equal(0, created.GetProperty("processedCount").GetInt32());
        Assert.Equal(0, created.GetProperty("failedCount").GetInt32());
        Assert.Equal(owner.UserId, created.GetProperty("requestedByUserId").GetGuid());
        Assert.Equal(64, created.GetProperty("configurationHash").GetString()!.Length);
        Assert.Equal(JsonValueKind.Null, created.GetProperty("outputSummary").ValueKind);
        Assert.Equal(JsonValueKind.Null, created.GetProperty("startedAtUtc").ValueKind);

        var completed = await AnalysisApiTestSupport.WaitForRunStatusAsync(
            owner.Client,
            published.ProjectId,
            published.DatasetId,
            1,
            runId,
            "Completed");

        Assert.Equal(3, completed.GetProperty("processedCount").GetInt32());
        Assert.Equal(0, completed.GetProperty("failedCount").GetInt32());
        Assert.Equal("persian_standard-1.0.0", completed.GetProperty("pipelineVersion").GetString());
        Assert.Equal("0.1.0", completed.GetProperty("serviceVersion").GetString());
        Assert.Equal("1.0.0", completed.GetProperty("summarySchemaVersion").GetString());
        Assert.Equal(JsonValueKind.String, completed.GetProperty("startedAtUtc").ValueKind);
        Assert.Equal(JsonValueKind.String, completed.GetProperty("completedAtUtc").ValueKind);
        Assert.Equal(JsonValueKind.Null, completed.GetProperty("failedAtUtc").ValueKind);
        Assert.Equal(JsonValueKind.Null, completed.GetProperty("errorCode").ValueKind);

        var summary = completed.GetProperty("outputSummary");
        Assert.Equal("1.0.0", summary.GetProperty("schemaVersion").GetString());
        Assert.Equal(3, summary.GetProperty("inputCount").GetInt32());
        Assert.Equal(3, summary.GetProperty("completedDocumentCount").GetInt32());
        Assert.Equal(0, summary.GetProperty("failedDocumentCount").GetInt32());
        Assert.True(summary.GetProperty("totalRawCharacters").GetInt64() > 0);
        Assert.True(summary.GetProperty("totalTokens").GetInt64() > 0);
        Assert.Equal("persian_standard-1.0.0", summary.GetProperty("pipelineVersion").GetString());
        Assert.Equal("0.1.0", summary.GetProperty("serviceVersion").GetString());
        Assert.Equal("python-integration-configuration-hash", summary.GetProperty("pythonConfigurationHash").GetString());
        Assert.Equal("hazm", summary.GetProperty("tokenizerImplementation").GetString());
        Assert.Equal("0.12.1", summary.GetProperty("tokenizerVersion").GetString());
        Assert.Equal("1", summary.GetProperty("tokenizerAdapterVersion").GetString());

        Assert.Equal(3, _factory.Client.ProcessCallCount);
        Assert.All(_factory.Client.Requests, request =>
        {
            Assert.Equal("persian", request.Options!.DigitPolicy);
            Assert.Equal("collapse", request.Options.WhitespaceMode);
        });

        var firstPageResponse = await owner.Client.GetAsync($"{path}/{runId}/results?page=1&pageSize=2");
        Assert.Equal(HttpStatusCode.OK, firstPageResponse.StatusCode);
        var firstPage = await firstPageResponse.ReadJsonAsync();
        Assert.Equal(3, firstPage.GetProperty("totalCount").GetInt32());
        Assert.Equal(1, firstPage.GetProperty("page").GetInt32());
        Assert.Equal(2, firstPage.GetProperty("pageSize").GetInt32());
        Assert.Equal(2, firstPage.GetProperty("totalPages").GetInt32());
        var firstItems = firstPage.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(2, firstItems.Length);
        Assert.Equal(1, firstItems[0].GetProperty("documentOrder").GetInt32());
        Assert.Equal(2, firstItems[1].GetProperty("documentOrder").GetInt32());
        Assert.All(firstItems, item =>
        {
            Assert.Equal("Completed", item.GetProperty("status").GetString());
            Assert.True(item.GetProperty("rawCharacterCount").GetInt32() > 0);
            Assert.True(item.GetProperty("tokenCount").GetInt32() > 0);
            Assert.Equal(64, item.GetProperty("textHash").GetString()!.Length);
            Assert.False(item.TryGetProperty("text", out _));
            Assert.False(item.TryGetProperty("normalizedText", out _));
            Assert.False(item.TryGetProperty("tokens", out _));
        });

        var secondPageResponse = await owner.Client.GetAsync($"{path}/{runId}/results?page=2&pageSize=2");
        Assert.Equal(HttpStatusCode.OK, secondPageResponse.StatusCode);
        var secondPage = await secondPageResponse.ReadJsonAsync();
        Assert.Equal(3, secondPage.GetProperty("totalCount").GetInt32());
        Assert.Equal(2, secondPage.GetProperty("page").GetInt32());
        var secondItems = secondPage.GetProperty("items").EnumerateArray().ToArray();
        Assert.Single(secondItems);
        Assert.Equal(3, secondItems[0].GetProperty("documentOrder").GetInt32());

        var documentTexts = new List<string>();
        foreach (var documentId in published.DocumentIds)
        {
            var documentResponse = await owner.Client.GetAsync(
                $"/api/v1/projects/{published.ProjectId}/datasets/{published.DatasetId}/versions/1/documents/{documentId}");
            Assert.Equal(HttpStatusCode.OK, documentResponse.StatusCode);
            documentTexts.Add((await documentResponse.ReadJsonAsync()).GetProperty("text").GetString()!);
        }

        Assert.Equal(
            published.Texts.OrderBy(text => text, StringComparer.Ordinal),
            documentTexts.OrderBy(text => text, StringComparer.Ordinal));
    }

    [Fact]
    public async Task CreateAnalysis_ActiveDuplicateReturns409_AndDifferentConfigurationIsAllowed()
    {
        var owner = await DatasetApiTestSupport.CreateUserAsync(_factory, _anonymous, "analysis-duplicate");
        var published = await AnalysisApiTestSupport.CreatePublishedDatasetAsync(owner, "متن برای پردازش همزمان");
        var path = AnalysisApiTestSupport.RunsPath(published.ProjectId, published.DatasetId, 1);

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _factory.Client.ProcessHandler = async (request, cancellationToken) =>
        {
            started.TrySetResult();
            await gate.Task.WaitAsync(cancellationToken);
            return FakeAnalysisWorkerNlpClient.BuildDefault(request);
        };

        var firstResponse = await owner.Client.PostAsJsonAsync(path, DefaultRunBody());
        Assert.Equal(HttpStatusCode.Accepted, firstResponse.StatusCode);
        var firstRunId = (await firstResponse.ReadJsonAsync()).GetProperty("id").GetGuid();

        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var processing = await (await owner.Client.GetAsync($"{path}/{firstRunId}")).ReadJsonAsync();
        Assert.Equal("Processing", processing.GetProperty("status").GetString());
        Assert.Equal(1, processing.GetProperty("inputCount").GetInt32());

        var duplicateResponse = await owner.Client.PostAsJsonAsync(path, DefaultRunBody());
        Assert.Equal(HttpStatusCode.Conflict, duplicateResponse.StatusCode);
        var duplicateError = await duplicateResponse.ReadJsonAsync();
        Assert.Equal("resource.conflict", duplicateError.GetProperty("error").GetProperty("code").GetString());
        Assert.Contains(
            "active analysis run",
            duplicateError.GetProperty("error").GetProperty("message").GetString(),
            StringComparison.OrdinalIgnoreCase);

        var differentResponse = await owner.Client.PostAsJsonAsync(
            path,
            new { analysisType = "TextPreprocessing", options = new { digitPolicy = "latin" } });
        Assert.Equal(HttpStatusCode.Accepted, differentResponse.StatusCode);
        var differentRunId = (await differentResponse.ReadJsonAsync()).GetProperty("id").GetGuid();
        Assert.NotEqual(firstRunId, differentRunId);

        gate.TrySetResult();

        var firstCompleted = await AnalysisApiTestSupport.WaitForRunStatusAsync(
            owner.Client, published.ProjectId, published.DatasetId, 1, firstRunId, "Completed");
        var secondCompleted = await AnalysisApiTestSupport.WaitForRunStatusAsync(
            owner.Client, published.ProjectId, published.DatasetId, 1, differentRunId, "Completed");
        Assert.Equal("Completed", firstCompleted.GetProperty("status").GetString());
        Assert.Equal("Completed", secondCompleted.GetProperty("status").GetString());
        Assert.Equal(2, _factory.Client.ProcessCallCount);

        var list = await (await owner.Client.GetAsync(path)).ReadJsonAsync();
        Assert.Equal(2, list.GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task WorkerFailure_MarksRunFailedWithSafeErrorAndPartialDocumentResults()
    {
        var owner = await DatasetApiTestSupport.CreateUserAsync(_factory, _anonymous, "analysis-failure");
        var published = await AnalysisApiTestSupport.CreatePublishedDatasetAsync(
            owner,
            "متن محرمانه اول برای آزمایش",
            "متن محرمانه دوم برای آزمایش");
        var path = AnalysisApiTestSupport.RunsPath(published.ProjectId, published.DatasetId, 1);

        var calls = 0;
        _factory.Client.ProcessHandler = (request, _) =>
        {
            if (Interlocked.Increment(ref calls) == 2)
            {
                throw new ExternalServiceException("The AI service is unavailable.");
            }

            return Task.FromResult(FakeAnalysisWorkerNlpClient.BuildDefault(request));
        };

        var createResponse = await owner.Client.PostAsJsonAsync(path, DefaultRunBody());
        Assert.Equal(HttpStatusCode.Accepted, createResponse.StatusCode);
        var runId = (await createResponse.ReadJsonAsync()).GetProperty("id").GetGuid();

        var failed = await AnalysisApiTestSupport.WaitForRunStatusAsync(
            owner.Client, published.ProjectId, published.DatasetId, 1, runId, "Failed");

        Assert.Equal("analysis.external_service_failed", failed.GetProperty("errorCode").GetString());
        Assert.Equal("The AI service is unavailable.", failed.GetProperty("errorMessage").GetString());
        Assert.Equal(1, failed.GetProperty("processedCount").GetInt32());
        Assert.Equal(1, failed.GetProperty("failedCount").GetInt32());
        Assert.Equal(JsonValueKind.Null, failed.GetProperty("completedAtUtc").ValueKind);
        Assert.Equal(JsonValueKind.String, failed.GetProperty("failedAtUtc").ValueKind);
        Assert.Equal(JsonValueKind.Null, failed.GetProperty("outputSummary").ValueKind);
        Assert.Equal(2, _factory.Client.ProcessCallCount);

        var runJson = await owner.Client.GetStringAsync($"{path}/{runId}");
        Assert.DoesNotContain("Exception", runJson, StringComparison.Ordinal);
        Assert.DoesNotContain("stackTrace", runJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("http://", runJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("محرمانه", runJson, StringComparison.Ordinal);

        var resultsResponse = await owner.Client.GetAsync($"{path}/{runId}/results");
        Assert.Equal(HttpStatusCode.OK, resultsResponse.StatusCode);
        var resultsJson = await resultsResponse.Content.ReadAsStringAsync();
        Assert.DoesNotContain("محرمانه", resultsJson, StringComparison.Ordinal);
        using var resultsDocument = JsonDocument.Parse(resultsJson);
        var results = resultsDocument.RootElement;
        Assert.Equal(2, results.GetProperty("totalCount").GetInt32());
        var items = results.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(2, items.Length);
        Assert.Equal("Completed", items[0].GetProperty("status").GetString());
        Assert.Equal("Failed", items[1].GetProperty("status").GetString());
        Assert.Equal("analysis.document_processing_failed", items[1].GetProperty("errorCode").GetString());
        Assert.Equal("The document could not be analyzed.", items[1].GetProperty("errorMessage").GetString());
        Assert.Equal(0, items[1].GetProperty("tokenCount").GetInt32());
    }

    [Fact]
    public async Task CreateAnalysis_EnforcesAuthenticationAuthorizationVersionAndPayloadValidation()
    {
        var owner = await DatasetApiTestSupport.CreateUserAsync(_factory, _anonymous, "analysis-validation-owner");
        var published = await AnalysisApiTestSupport.CreatePublishedDatasetAsync(owner);
        var path = AnalysisApiTestSupport.RunsPath(published.ProjectId, published.DatasetId, 1);

        var outsider = await DatasetApiTestSupport.CreateUserAsync(_factory, _anonymous, "analysis-validation-outsider");
        var viewer = await DatasetApiTestSupport.CreateUserAsync(_factory, _anonymous, "analysis-validation-viewer");
        await DatasetApiTestSupport.AddMemberAsync(
            owner.Client, published.ProjectId, viewer.UserId, nameof(ProjectRole.Viewer));
        var reviewer = await DatasetApiTestSupport.CreateUserAsync(
            _factory, _anonymous, "analysis-validation-reviewer", RoleNames.Reviewer);
        await DatasetApiTestSupport.AddMemberAsync(
            owner.Client, published.ProjectId, reviewer.UserId, nameof(ProjectRole.Reviewer));

        var anonymousResponse = await _anonymous.PostAsJsonAsync(path, DefaultRunBody());
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousResponse.StatusCode);

        foreach (var forbidden in new[] { outsider, viewer, reviewer })
        {
            var response = await forbidden.Client.PostAsJsonAsync(path, DefaultRunBody());
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        var invalidType = await owner.Client.PostAsJsonAsync(path, new { analysisType = "HateSpeech" });
        Assert.Equal(HttpStatusCode.BadRequest, invalidType.StatusCode);
        var invalidTypePayload = await invalidType.ReadJsonAsync();
        Assert.Equal("validation.failed", invalidTypePayload.GetProperty("error").GetProperty("code").GetString());
        Assert.True(invalidTypePayload.GetProperty("error").GetProperty("details").TryGetProperty("AnalysisType", out _));

        var invalidOptions = await owner.Client.PostAsJsonAsync(
            path,
            new { analysisType = "TextPreprocessing", options = new { digitPolicy = "roman" } });
        Assert.Equal(HttpStatusCode.BadRequest, invalidOptions.StatusCode);

        var missingVersion = await owner.Client.PostAsJsonAsync(
            AnalysisApiTestSupport.RunsPath(published.ProjectId, published.DatasetId, 2),
            DefaultRunBody());
        Assert.Equal(HttpStatusCode.NotFound, missingVersion.StatusCode);

        var draft = await AnalysisApiTestSupport.CreateDraftDatasetAsync(owner, published.ProjectId);
        var draftPath = AnalysisApiTestSupport.RunsPath(published.ProjectId, draft.DatasetId, 1);
        var draftResponse = await owner.Client.PostAsJsonAsync(draftPath, DefaultRunBody());
        Assert.Equal(HttpStatusCode.Conflict, draftResponse.StatusCode);
        var draftError = await draftResponse.ReadJsonAsync();
        Assert.Equal("resource.conflict", draftError.GetProperty("error").GetProperty("code").GetString());
        Assert.Contains(
            "published",
            draftError.GetProperty("error").GetProperty("message").GetString(),
            StringComparison.OrdinalIgnoreCase);
        Assert.Empty((await (await owner.Client.GetAsync($"{path}")).ReadJsonAsync())
            .GetProperty("items").EnumerateArray());

        var collaborator = await DatasetApiTestSupport.CreateUserAsync(_factory, _anonymous, "analysis-validation-collab");
        await DatasetApiTestSupport.AddMemberAsync(
            owner.Client, published.ProjectId, collaborator.UserId, nameof(ProjectRole.Collaborator));
        var collaboratorCreate = await collaborator.Client.PostAsJsonAsync(path, DefaultRunBody());
        Assert.Equal(HttpStatusCode.Accepted, collaboratorCreate.StatusCode);
        var collaboratorRunId = (await collaboratorCreate.ReadJsonAsync()).GetProperty("id").GetGuid();
        var collaboratorCompleted = await AnalysisApiTestSupport.WaitForRunStatusAsync(
            collaborator.Client, published.ProjectId, published.DatasetId, 1, collaboratorRunId, "Completed");
        Assert.Equal(collaborator.UserId, collaboratorCompleted.GetProperty("requestedByUserId").GetGuid());

        var admin = await DatasetApiTestSupport.CreateUserAsync(
            _factory, _anonymous, "analysis-validation-admin", RoleNames.Administrator);
        var adminCreate = await admin.Client.PostAsJsonAsync(path, DefaultRunBody());
        Assert.Equal(HttpStatusCode.Accepted, adminCreate.StatusCode);
        var adminRunId = (await adminCreate.ReadJsonAsync()).GetProperty("id").GetGuid();
        await AnalysisApiTestSupport.WaitForRunStatusAsync(
            admin.Client, published.ProjectId, published.DatasetId, 1, adminRunId, "Completed");
    }

    [Fact]
    public async Task ReadEndpoints_EnforcePublishedVersionVisibilityAuthorizationPaginationAndNotFound()
    {
        var owner = await DatasetApiTestSupport.CreateUserAsync(_factory, _anonymous, "analysis-read-owner");
        var published = await AnalysisApiTestSupport.CreatePublishedDatasetAsync(
            owner,
            "متن اول خواندن",
            "متن دوم خواندن");
        var path = AnalysisApiTestSupport.RunsPath(published.ProjectId, published.DatasetId, 1);

        var createResponse = await owner.Client.PostAsJsonAsync(path, DefaultRunBody());
        Assert.Equal(HttpStatusCode.Accepted, createResponse.StatusCode);
        var runId = (await createResponse.ReadJsonAsync()).GetProperty("id").GetGuid();
        await AnalysisApiTestSupport.WaitForRunStatusAsync(
            owner.Client, published.ProjectId, published.DatasetId, 1, runId, "Completed");

        var viewer = await DatasetApiTestSupport.CreateUserAsync(_factory, _anonymous, "analysis-read-viewer");
        await DatasetApiTestSupport.AddMemberAsync(
            owner.Client, published.ProjectId, viewer.UserId, nameof(ProjectRole.Viewer));
        var reviewer = await DatasetApiTestSupport.CreateUserAsync(
            _factory, _anonymous, "analysis-read-reviewer", RoleNames.Reviewer);
        await DatasetApiTestSupport.AddMemberAsync(
            owner.Client, published.ProjectId, reviewer.UserId, nameof(ProjectRole.Reviewer));
        var collaborator = await DatasetApiTestSupport.CreateUserAsync(_factory, _anonymous, "analysis-read-collab");
        await DatasetApiTestSupport.AddMemberAsync(
            owner.Client, published.ProjectId, collaborator.UserId, nameof(ProjectRole.Collaborator));
        var outsider = await DatasetApiTestSupport.CreateUserAsync(_factory, _anonymous, "analysis-read-outsider");
        var admin = await DatasetApiTestSupport.CreateUserAsync(
            _factory, _anonymous, "analysis-read-admin", RoleNames.Administrator);

        foreach (var reader in new[] { viewer, reviewer, collaborator, admin })
        {
            var listResponse = await reader.Client.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
            var listPayload = await listResponse.ReadJsonAsync();
            Assert.Equal(1, listPayload.GetProperty("totalCount").GetInt32());
            Assert.Equal(runId, listPayload.GetProperty("items")[0].GetProperty("id").GetGuid());

            var detailResponse = await reader.Client.GetAsync($"{path}/{runId}");
            Assert.Equal(HttpStatusCode.OK, detailResponse.StatusCode);
            var detailPayload = await detailResponse.ReadJsonAsync();
            Assert.Equal("Completed", detailPayload.GetProperty("status").GetString());
            Assert.Equal(JsonValueKind.Object, detailPayload.GetProperty("outputSummary").ValueKind);

            var resultsResponse = await reader.Client.GetAsync($"{path}/{runId}/results");
            Assert.Equal(HttpStatusCode.OK, resultsResponse.StatusCode);
            Assert.Equal(2, (await resultsResponse.ReadJsonAsync()).GetProperty("totalCount").GetInt32());
        }

        var collaboratorCreate = await collaborator.Client.PostAsJsonAsync(
            path,
            new { analysisType = "TextPreprocessing", options = new { digitPolicy = "latin" } });
        Assert.Equal(HttpStatusCode.Accepted, collaboratorCreate.StatusCode);
        var collaboratorRunId = (await collaboratorCreate.ReadJsonAsync()).GetProperty("id").GetGuid();
        await AnalysisApiTestSupport.WaitForRunStatusAsync(
            collaborator.Client, published.ProjectId, published.DatasetId, 1, collaboratorRunId, "Completed");

        foreach (var anonymousRead in new[]
                 {
                     $"{path}",
                     $"{path}/{runId}",
                     $"{path}/{runId}/results"
                 })
        {
            var response = await _anonymous.GetAsync(anonymousRead);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        foreach (var forbiddenRead in new[]
                 {
                     path,
                     $"{path}/{runId}",
                     $"{path}/{runId}/results"
                 })
        {
            var response = await outsider.Client.GetAsync(forbiddenRead);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        var pageOne = await (await viewer.Client.GetAsync($"{path}/{runId}/results?page=1&pageSize=1")).ReadJsonAsync();
        Assert.Equal(2, pageOne.GetProperty("totalCount").GetInt32());
        Assert.Equal(2, pageOne.GetProperty("totalPages").GetInt32());
        Assert.Equal(1, pageOne.GetProperty("items")[0].GetProperty("documentOrder").GetInt32());
        var pageTwo = await (await viewer.Client.GetAsync($"{path}/{runId}/results?page=2&pageSize=1")).ReadJsonAsync();
        Assert.Equal(2, pageTwo.GetProperty("items")[0].GetProperty("documentOrder").GetInt32());

        foreach (var invalidQuery in new[] { "?page=0", "?pageSize=101", "?page=1&pageSize=0" })
        {
            var invalidResults = await viewer.Client.GetAsync($"{path}/{runId}/results{invalidQuery}");
            Assert.Equal(HttpStatusCode.BadRequest, invalidResults.StatusCode);
            var invalidRuns = await viewer.Client.GetAsync($"{path}{invalidQuery}");
            Assert.Equal(HttpStatusCode.BadRequest, invalidRuns.StatusCode);
        }

        Assert.Equal(
            HttpStatusCode.NotFound,
            (await owner.Client.GetAsync($"{path}/{Guid.CreateVersion7()}")).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await owner.Client.GetAsync($"{path}/{Guid.CreateVersion7()}/results")).StatusCode);

        var second = await AnalysisApiTestSupport.CreatePublishedDatasetAsync(owner, "متن مجموعه دوم");
        var secondPath = AnalysisApiTestSupport.RunsPath(second.ProjectId, second.DatasetId, 1);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await owner.Client.GetAsync($"{secondPath}/{runId}")).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await owner.Client.GetAsync($"{secondPath}/{runId}/results")).StatusCode);

        var draft = await AnalysisApiTestSupport.CreateDraftDatasetAsync(owner, published.ProjectId);
        var draftPath = AnalysisApiTestSupport.RunsPath(published.ProjectId, draft.DatasetId, 1);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.Client.GetAsync(draftPath)).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await owner.Client.GetAsync($"{draftPath}/{Guid.CreateVersion7()}")).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await owner.Client.GetAsync($"{draftPath}/{Guid.CreateVersion7()}/results")).StatusCode);

        var deleteResponse = await owner.Client.DeleteAsync(
            $"/api/v1/projects/{published.ProjectId}/datasets/{published.DatasetId}");
        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.Client.GetAsync(path)).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await owner.Client.GetAsync($"{path}/{runId}")).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await owner.Client.GetAsync($"{path}/{runId}/results")).StatusCode);
    }

    [Fact]
    public async Task OpenApi_DocumentsAnalysisRunRoutesWithSecurityAndErrorResponses()
    {
        var response = await _anonymous.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths").EnumerateObject()
            .ToDictionary(property => property.Name, property => property.Value, StringComparer.Ordinal);

        var operations = new (string PathSuffix, string Method, string SuccessStatus, string[] ErrorStatuses, bool HasBody)[]
        {
            ("/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/analysis-runs",
                "post", "202", ["400", "401", "403", "404", "409"], true),
            ("/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/analysis-runs",
                "get", "200", ["400", "401", "403", "404"], false),
            ("/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/analysis-runs/{runId}",
                "get", "200", ["401", "403", "404"], false),
            ("/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/analysis-runs/{runId}/results",
                "get", "200", ["400", "401", "403", "404"], false)
        };

        foreach (var expected in operations)
        {
            var normalizedPath = "/api/v1" + expected.PathSuffix;
            Assert.True(paths.TryGetValue(normalizedPath, out var path), $"Missing path {normalizedPath}.");
            Assert.True(
                path.TryGetProperty(expected.Method, out var operation),
                $"Missing {expected.Method.ToUpperInvariant()} {normalizedPath}.");

            Assert.False(string.IsNullOrWhiteSpace(operation.GetProperty("summary").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(operation.GetProperty("description").GetString()));
            Assert.Contains(
                "Analysis Runs",
                operation.GetProperty("tags").EnumerateArray().Select(tag => tag.GetString()));

            var security = operation.GetProperty("security").EnumerateArray();
            Assert.Contains(security, requirement => requirement.TryGetProperty("Bearer", out _));

            var responses = operation.GetProperty("responses");
            Assert.True(
                responses.TryGetProperty(expected.SuccessStatus, out _),
                $"Missing {expected.SuccessStatus} response for {expected.Method} {normalizedPath}.");
            foreach (var errorStatus in expected.ErrorStatuses)
            {
                Assert.True(
                    responses.TryGetProperty(errorStatus, out _),
                    $"Missing {errorStatus} response for {expected.Method} {normalizedPath}.");
            }

            var hasBody = operation.TryGetProperty("requestBody", out var requestBody) &&
                          requestBody.TryGetProperty("content", out _);
            Assert.Equal(expected.HasBody, hasBody);
        }
    }
}
