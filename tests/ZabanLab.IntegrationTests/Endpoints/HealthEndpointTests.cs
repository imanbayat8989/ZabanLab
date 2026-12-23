using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace ZabanLab.IntegrationTests.Endpoints;

public sealed class HealthEndpointTests : IClassFixture<ZabanLabApiFactory>
{
    private readonly HttpClient _client;

    public HealthEndpointTests(ZabanLabApiFactory factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task GetHealth_ReturnsHealthyPayload()
    {
        var response = await _client.GetAsync("/api/v1/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Healthy", payload.GetProperty("status").GetString());
        Assert.Equal("ZabanLab API", payload.GetProperty("application").GetString());
        Assert.Equal("v1", payload.GetProperty("apiVersion").GetString());
        Assert.True(payload.TryGetProperty("timestampUtc", out _));
    }

    [Fact]
    public async Task GetHealth_AddsCorrelationIdHeader()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/health");
        request.Headers.Add("X-Correlation-ID", "test-correlation-id");

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("test-correlation-id", response.Headers.GetValues("X-Correlation-ID").Single());
    }

    [Fact]
    public async Task GetReadiness_ReportsDatabaseCheck()
    {
        var response = await _client.GetAsync("/api/v1/health/ready");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Healthy", payload.GetProperty("status").GetString());
        Assert.True(payload.GetProperty("checks").TryGetProperty("database", out var database));
        Assert.Equal("Healthy", database.GetProperty("status").GetString());
    }
}
