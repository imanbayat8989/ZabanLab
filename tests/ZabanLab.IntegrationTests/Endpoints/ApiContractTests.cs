using System.Net;
using System.Text.Json;

namespace ZabanLab.IntegrationTests.Endpoints;

public sealed class ApiContractTests : IClassFixture<ZabanLabApiFactory>
{
    private readonly HttpClient _client;

    public ApiContractTests(ZabanLabApiFactory factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task OpenApiDocument_IsServed()
    {
        var response = await _client.GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.StartsWith("3.1", document.RootElement.GetProperty("openapi").GetString());
        Assert.True(document.RootElement.GetProperty("paths").EnumerateObject().Any());
    }

    [Fact]
    public async Task OpenApiDocument_ContainsPhase3WorkflowPaths()
    {
        var response = await _client.GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths").EnumerateObject()
            .Select(property => property.Name)
            .ToArray();

        Assert.Contains(paths, path => path.EndsWith("/projects/{projectId}/members", StringComparison.Ordinal));
        Assert.Contains(paths, path => path.EndsWith("/projects/{projectId}/submit-for-review", StringComparison.Ordinal));
        Assert.Contains(paths, path => path.EndsWith("/projects/{projectId}/withdraw-review", StringComparison.Ordinal));
        Assert.Contains(paths, path => path.EndsWith("/projects/{projectId}/reviews", StringComparison.Ordinal));
        Assert.Contains(paths, path => path.EndsWith("/projects/{projectId}/reviews/{reviewId}/decision", StringComparison.Ordinal));
        Assert.Contains(paths, path => path.EndsWith("/projects/{projectId}/activity", StringComparison.Ordinal));
        Assert.Contains(paths, path => path.EndsWith("/reviews/mine", StringComparison.Ordinal));
        Assert.Contains(paths, path => path.EndsWith("/projects/deleted", StringComparison.Ordinal));
    }

    [Fact]
    public async Task OpenApiDocument_ContainsPhase4DatasetOperationsAndDocumentation()
    {
        var response = await _client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths").EnumerateObject()
            .ToDictionary(property => property.Name, property => property.Value, StringComparer.Ordinal);

        var operations = new (string PathSuffix, string Method, string Tag, string SuccessStatus, string[] ErrorStatuses, bool HasBody)[]
        {
            ("/projects/{projectId}/datasets", "post", "Datasets", "201", ["400", "401", "403", "404", "409"], true),
            ("/projects/{projectId}/datasets", "get", "Datasets", "200", ["400", "401", "403", "404"], false),
            ("/projects/{projectId}/datasets/{datasetId}", "get", "Datasets", "200", ["401", "403", "404"], false),
            ("/projects/{projectId}/datasets/{datasetId}", "put", "Datasets", "200", ["400", "401", "403", "404", "409"], true),
            ("/projects/{projectId}/datasets/{datasetId}", "delete", "Datasets", "204", ["401", "403", "404", "409"], false),
            ("/projects/{projectId}/datasets/{datasetId}/deprecate", "post", "Datasets", "200", ["401", "403", "404", "409"], false),
            ("/projects/{projectId}/datasets/{datasetId}/archive", "post", "Datasets", "200", ["401", "403", "404", "409"], false),
            ("/projects/{projectId}/datasets/{datasetId}/activity", "get", "Dataset Activity", "200", ["400", "401", "403", "404"], false),
            ("/datasets/deleted", "get", "Dataset Audit", "200", ["400", "401", "403"], false),
            ("/projects/{projectId}/datasets/{datasetId}/versions", "get", "Dataset Versions", "200", ["400", "401", "403", "404"], false),
            ("/projects/{projectId}/datasets/{datasetId}/versions", "post", "Dataset Versions", "201", ["400", "401", "403", "404", "409"], true),
            ("/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}", "get", "Dataset Versions", "200", ["401", "403", "404"], false),
            ("/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}", "put", "Dataset Versions", "200", ["400", "401", "403", "404", "409"], true),
            ("/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/discard", "post", "Dataset Versions", "200", ["401", "403", "404", "409"], false),
            ("/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/publish", "post", "Dataset Versions", "200", ["401", "403", "404", "409"], false),
            ("/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/validate", "post", "Dataset Validation", "201", ["401", "403", "404", "409"], false),
            ("/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/validation-runs", "get", "Dataset Validation", "200", ["400", "401", "403", "404"], false),
            ("/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/validation-runs/{runId}", "get", "Dataset Validation", "200", ["401", "403", "404"], false),
            ("/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/documents", "get", "Dataset Documents", "200", ["400", "401", "403", "404"], false),
            ("/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/documents", "post", "Dataset Documents", "201", ["400", "401", "403", "404", "409"], true),
            ("/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/documents/{documentId}", "get", "Dataset Documents", "200", ["401", "403", "404"], false),
            ("/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/documents/{documentId}", "put", "Dataset Documents", "200", ["400", "401", "403", "404", "409"], true),
            ("/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/documents/{documentId}", "delete", "Dataset Documents", "204", ["401", "403", "404", "409"], false),
            ("/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/assets", "get", "Dataset Assets", "200", ["400", "401", "403", "404"], false),
            ("/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/assets", "post", "Dataset Assets", "201", ["400", "401", "403", "404", "409"], true),
            ("/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/assets/{assetId}", "get", "Dataset Assets", "200", ["401", "403", "404"], false),
            ("/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/assets/{assetId}/download", "get", "Dataset Assets", "200", ["401", "403", "404"], false),
            ("/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/assets/{assetId}", "delete", "Dataset Assets", "204", ["401", "403", "404", "409"], false),
            ("/projects/{projectId}/datasets/{datasetId}/assets/{assetId}", "get", "Dataset Assets", "200", ["401", "403", "404"], false),
            ("/projects/{projectId}/datasets/{datasetId}/assets/{assetId}/download", "get", "Dataset Assets", "200", ["401", "403", "404"], false),
            ("/projects/{projectId}/datasets/{datasetId}/assets/{assetId}", "delete", "Dataset Assets", "204", ["401", "403", "404", "409"], false)
        };

        Assert.Equal(31, operations.Length);

        foreach (var expected in operations)
        {
            var normalizedPath = "/api/v1" + expected.PathSuffix;
            Assert.True(paths.TryGetValue(normalizedPath, out var path), $"Missing path {normalizedPath}.");
            Assert.True(path.TryGetProperty(expected.Method, out var operation),
                $"Missing {expected.Method.ToUpperInvariant()} {normalizedPath}.");

            Assert.False(string.IsNullOrWhiteSpace(operation.GetProperty("summary").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(operation.GetProperty("description").GetString()));
            Assert.Contains(expected.Tag, operation.GetProperty("tags").EnumerateArray()
                .Select(tag => tag.GetString()));

            var security = operation.GetProperty("security").EnumerateArray();
            Assert.Contains(security, requirement => requirement.TryGetProperty("Bearer", out _));

            var responses = operation.GetProperty("responses");
            Assert.True(responses.TryGetProperty(expected.SuccessStatus, out _),
                $"Missing {expected.SuccessStatus} response for {expected.Method} {normalizedPath}.");
            foreach (var errorStatus in expected.ErrorStatuses)
            {
                Assert.True(responses.TryGetProperty(errorStatus, out _),
                    $"Missing {errorStatus} response for {expected.Method} {normalizedPath}.");
            }

            if (expected.HasBody)
            {
                Assert.True(operation.TryGetProperty("requestBody", out var requestBody),
                    $"Missing request body for {expected.Method} {normalizedPath}.");
                var content = requestBody.GetProperty("content");
                Assert.True(content.EnumerateObject().Any(),
                    $"Missing request content for {expected.Method} {normalizedPath}.");

                if (expected.PathSuffix.EndsWith("/assets", StringComparison.Ordinal))
                {
                    Assert.True(content.TryGetProperty("multipart/form-data", out var multipart));
                    Assert.True(multipart.GetProperty("schema").EnumerateObject().Any());
                }
                else
                {
                    Assert.True(content.TryGetProperty("application/json", out var json));
                    Assert.True(json.GetProperty("schema").EnumerateObject().Any());
                }
            }
        }

        var components = document.RootElement.GetProperty("components");
        Assert.True(components.GetProperty("securitySchemes").TryGetProperty("Bearer", out var bearer));
        Assert.Equal("bearer", bearer.GetProperty("scheme").GetString());
    }

    [Fact]
    public async Task UnknownRoute_ReturnsNotFound()
    {
        var response = await _client.GetAsync("/api/v1/does-not-exist");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task UnversionedApiRoute_ReturnsNotFound()
    {
        var response = await _client.GetAsync("/api/system/info");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
