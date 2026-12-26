using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ZabanLab.IntegrationTests.TestSupport;

namespace ZabanLab.IntegrationTests.Endpoints;

public sealed class RealServiceFactAttribute : FactAttribute
{
    public RealServiceFactAttribute()
    {
        var baseUrl = Environment.GetEnvironmentVariable("ZABANLAB_AI_SERVICE_URL");
        var apiKey = Environment.GetEnvironmentVariable("ZABANLAB_AI_SERVICE_KEY");

        if (string.IsNullOrWhiteSpace(baseUrl) || string.IsNullOrWhiteSpace(apiKey))
        {
            Skip = "Set ZABANLAB_AI_SERVICE_URL and ZABANLAB_AI_SERVICE_KEY to run the real Python service test.";
        }
    }
}

public sealed class PersianNlpRealServiceTests
{
    [RealServiceFact]
    public async Task RealPythonService_ProcessesPersianTextAndReportsHealth()
    {
        var baseUrl = Environment.GetEnvironmentVariable("ZABANLAB_AI_SERVICE_URL")!;
        var apiKey = Environment.GetEnvironmentVariable("ZABANLAB_AI_SERVICE_KEY")!;

        using var factory = new RealPersianNlpApiFactory(baseUrl, apiKey);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", JwtTestToken.Create());

        var input = "  كتاب هاي من ۱۲۳ نفر هستند و مي‌روند به خانه.  ";

        var processResponse = await client.PostAsJsonAsync("/api/v1/text/process", new
        {
            text = input
        });

        Assert.Equal(HttpStatusCode.OK, processResponse.StatusCode);

        var process = await processResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("کتاب های من ۱۲۳ نفر هستند و می‌روند به خانه.", process.GetProperty("normalizedText").GetString());
        Assert.Equal("persian_standard-1.0.0", process.GetProperty("pipelineVersion").GetString());
        Assert.False(string.IsNullOrWhiteSpace(process.GetProperty("configurationHash").GetString()));
        Assert.True(process.GetProperty("tokens").GetArrayLength() > 0);
        Assert.Equal(1, process.GetProperty("statistics").GetProperty("zwnjCount").GetInt32());

        var normalizeResponse = await client.PostAsJsonAsync("/api/v1/text/normalize", new
        {
            text = input
        });
        Assert.Equal(HttpStatusCode.OK, normalizeResponse.StatusCode);

        var tokenizeResponse = await client.PostAsJsonAsync("/api/v1/text/tokenize", new
        {
            text = input
        });
        Assert.Equal(HttpStatusCode.OK, tokenizeResponse.StatusCode);

        var statisticsResponse = await client.PostAsJsonAsync("/api/v1/text/statistics", new
        {
            text = input,
            includeTopWords = true,
            topWordsLimit = 3
        });
        Assert.Equal(HttpStatusCode.OK, statisticsResponse.StatusCode);
        var statistics = await statisticsResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(statistics.GetProperty("statistics").GetProperty("topWords").GetArrayLength() <= 3);

        var healthResponse = await client.GetAsync("/api/v1/health/ai");
        Assert.Equal(HttpStatusCode.OK, healthResponse.StatusCode);
        var health = await healthResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(health.GetProperty("available").GetBoolean());
        Assert.Equal("persian_standard-1.0.0", health.GetProperty("pipelineVersion").GetString());
    }
}
