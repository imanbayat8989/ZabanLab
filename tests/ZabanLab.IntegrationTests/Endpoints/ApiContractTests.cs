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
