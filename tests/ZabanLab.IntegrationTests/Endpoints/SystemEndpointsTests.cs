using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace ZabanLab.IntegrationTests.Endpoints;

public sealed class SystemEndpointsTests : IClassFixture<ZabanLabApiFactory>
{
    private readonly HttpClient _client;

    public SystemEndpointsTests(ZabanLabApiFactory factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task GetSystemInfo_ReturnsRuntimeInformation()
    {
        var response = await _client.GetAsync("/api/v1/system/info");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("ZabanLab API", payload.GetProperty("applicationName").GetString());
        Assert.Equal("Testing", payload.GetProperty("environment").GetString());
        Assert.Equal("v1", payload.GetProperty("apiVersion").GetString());
        Assert.Equal("PostgreSQL (Npgsql)", payload.GetProperty("databaseProvider").GetString());
        Assert.True(payload.GetProperty("aiService").TryGetProperty("baseUrl", out _));
        Assert.Equal("v1", payload.GetProperty("supportedApiVersions")[0].GetString());
    }

    [Fact]
    public async Task GetSystemInfo_DoesNotLeakSecrets()
    {
        var response = await _client.GetAsync("/api/v1/system/info");
        var body = await response.Content.ReadAsStringAsync();

        Assert.DoesNotContain("integration-test-signing-key", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Password=", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Host=", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GetSystemInfo_ReportsApiVersionHeader()
    {
        var response = await _client.GetAsync("/api/v1/system/info");

        Assert.True(response.Headers.Contains("api-supported-versions"));
    }
}
