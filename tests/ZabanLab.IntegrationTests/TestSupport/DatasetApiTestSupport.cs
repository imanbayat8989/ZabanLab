using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ZabanLab.Domain.Modules.Identity;

namespace ZabanLab.IntegrationTests.TestSupport;

internal sealed record DatasetApiUser(HttpClient Client, Guid UserId, string Email);

internal static class DatasetApiTestSupport
{
    public static async Task<DatasetApiUser> CreateUserAsync(
        PostgresApiFactory factory,
        HttpClient anonymousClient,
        string prefix,
        params string[]? roles)
    {
        var email = ApiTestClient.UniqueEmail(prefix);
        var registered = await anonymousClient.RegisterAsync(email);
        registered.EnsureSuccessStatusCode();

        if (roles is { Length: > 0 })
        {
            await factory.SetRolesAsync(email, roles);
        }

        var session = await anonymousClient.LoginAsync(email);
        var client = factory.CreateClient().WithToken(session.AccessToken);
        return new DatasetApiUser(client, session.UserId, email);
    }

    public static async Task<Guid> CreateProjectAsync(
        HttpClient ownerClient,
        string name,
        bool activate = true)
    {
        var created = await ownerClient.PostAsJsonAsync("/api/v1/projects", new
        {
            name,
            description = "Dataset API integration project",
            objectives = "Test dataset management endpoints",
            methodology = "Integration test"
        });

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var projectId = (await created.ReadJsonAsync()).GetProperty("id").GetGuid();

        if (activate)
        {
            var updated = await ownerClient.PutAsJsonAsync($"/api/v1/projects/{projectId}", new
            {
                name,
                description = "Dataset API integration project",
                objectives = "Test dataset management endpoints",
                methodology = "Integration test",
                status = "Active"
            });

            Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        }

        return projectId;
    }

    public static async Task AddMemberAsync(
        HttpClient ownerClient,
        Guid projectId,
        Guid userId,
        string role)
    {
        var response = await ownerClient.PostAsJsonAsync(
            $"/api/v1/projects/{projectId}/members",
            new { userId, role });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    public static async Task<JsonElement> CreateDatasetAsync(
        HttpClient client,
        Guid projectId,
        string name,
        string? description = "Dataset API test description",
        string? languageCode = "fa")
    {
        var response = await client.PostAsJsonAsync(
            $"/api/v1/projects/{projectId}/datasets",
            new { name, description, languageCode });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.ReadJsonAsync();
    }

    public static async Task<HttpResponseMessage> AddDocumentsAsync(
        HttpClient client,
        Guid projectId,
        Guid datasetId,
        int versionNumber,
        params object[] documents)
    {
        return await client.PostAsJsonAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/documents",
            new { documents });
    }

    public static async Task UpdateVersionMetadataAsync(
        HttpClient client,
        Guid projectId,
        Guid datasetId,
        int versionNumber,
        string? description = "Curated release",
        string? source = "Public posts collected for research",
        string? license = "CC-BY-4.0",
        string? sourceUrl = "https://example.org/source",
        string? citation = "Example Research Group (2026)")
    {
        var response = await client.PutAsJsonAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}",
            new { description, source, license, sourceUrl, citation });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    public static async Task<JsonElement> ValidateAsync(
        HttpClient client,
        Guid projectId,
        Guid datasetId,
        int versionNumber)
    {
        var response = await client.PostAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/validate",
            null);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.ReadJsonAsync();
    }

    public static async Task<JsonElement> PublishAsync(
        HttpClient client,
        Guid projectId,
        Guid datasetId,
        int versionNumber)
    {
        var response = await client.PostAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/publish",
            null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadJsonAsync();
    }

    public static async Task<JsonElement> CreatePublishedDatasetAsync(
        HttpClient ownerClient,
        Guid projectId,
        string datasetName)
    {
        var dataset = await CreateDatasetAsync(ownerClient, projectId, datasetName);
        var datasetId = dataset.GetProperty("id").GetGuid();

        await UpdateVersionMetadataAsync(ownerClient, projectId, datasetId, 1);

        var add = await AddDocumentsAsync(
            ownerClient,
            projectId,
            datasetId,
            1,
            new { externalId = "doc-1", title = "Sample", text = "این یک متن فارسی نمونه است." });
        Assert.Equal(HttpStatusCode.Created, add.StatusCode);

        await ValidateAsync(ownerClient, projectId, datasetId, 1);
        await PublishAsync(ownerClient, projectId, datasetId, 1);
        return dataset;
    }

    public static async Task<HttpResponseMessage> UploadAssetAsync(
        HttpClient client,
        Guid projectId,
        Guid datasetId,
        int versionNumber,
        string assetType,
        string fileName,
        byte[] content,
        string clientContentType = "application/octet-stream")
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(assetType), "assetType");

        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue(clientContentType);
        form.Add(file, "file", fileName);

        return await client.PostAsync(
            $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/assets",
            form);
    }

    public static string UniqueName(string prefix) => $"{prefix} {Guid.NewGuid():N}";
}
