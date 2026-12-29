using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Models.Ai;
using ZabanLab.IntegrationTests.TestSupport;

namespace ZabanLab.IntegrationTests.Endpoints;

public sealed class TextAnalysisEndpointTests : IClassFixture<PersianNlpApiFactory>
{
    private readonly PersianNlpApiFactory _factory;
    private readonly HttpClient _client;

    public TextAnalysisEndpointTests(PersianNlpApiFactory factory)
    {
        _factory = factory;
        _factory.Client.Reset();
        _client = factory.CreateAuthenticatedClient();
    }

    [Fact]
    public async Task Normalize_ReturnsNormalizedResult()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/text/normalize", new
        {
            text = "كتاب هاي من ۱۲۳ تا است.",
            options = new
            {
                digitPolicy = "persian",
                removeDiacritics = true
            }
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("کتاب‌های من ۱۲۳ تا است.", payload.GetProperty("normalizedText").GetString());
        Assert.Equal("persian_standard-1.0.0", payload.GetProperty("pipelineVersion").GetString());
        Assert.Equal("hash-1", payload.GetProperty("configurationHash").GetString());
        Assert.True(payload.GetProperty("appliedSteps").GetArrayLength() > 0);
        Assert.Equal("hazm", payload.GetProperty("appliedConfiguration")
            .GetProperty("tokenizer").GetProperty("implementation").GetString());

        Assert.Equal(1, _factory.Client.NormalizeCalls);
        Assert.Equal("كتاب هاي من ۱۲۳ تا است.", _factory.Client.LastTextRequest!.Text);
        Assert.Equal("persian", _factory.Client.LastTextRequest.Options!.DigitPolicy);
        Assert.True(_factory.Client.LastTextRequest.Options.RemoveDiacritics);
        Assert.Equal("collapse", _factory.Client.LastTextRequest.Options.WhitespaceMode);
    }

    [Fact]
    public async Task Tokenize_ReturnsTokens()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/text/tokenize", new
        {
            text = "سلام دنیا"
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        var token = payload.GetProperty("tokens").EnumerateArray().Single();
        Assert.Equal("سلام", token.GetProperty("text").GetString());
        Assert.Equal("word", token.GetProperty("type").GetString());
        Assert.Equal(0, token.GetProperty("start").GetInt32());
        Assert.Equal(4, token.GetProperty("end").GetInt32());

        Assert.Equal(1, _factory.Client.TokenizeCalls);
    }

    [Fact]
    public async Task Statistics_ReturnsStatisticsAndTopWords()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/text/statistics", new
        {
            text = "سلام دنیا",
            includeTopWords = true,
            topWordsLimit = 5
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        var statistics = payload.GetProperty("statistics");
        Assert.Equal(2, statistics.GetProperty("tokenCount").GetInt32());
        Assert.Equal(2, statistics.GetProperty("wordTokenCount").GetInt32());
        Assert.Equal(1, statistics.GetProperty("zwnjCount").GetInt32());
        Assert.Equal(2.5, statistics.GetProperty("averageWordLength").GetDouble());
        Assert.Equal("سلام", statistics.GetProperty("topWords")
            .EnumerateArray().Single().GetProperty("text").GetString());

        Assert.Equal(1, _factory.Client.StatisticsCalls);
        Assert.True(_factory.Client.LastStatisticsRequest!.IncludeTopWords);
        Assert.Equal(5, _factory.Client.LastStatisticsRequest.TopWordsLimit);
    }

    [Fact]
    public async Task Process_ReturnsTokensAndStatistics()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/text/process", new
        {
            text = "سلام دنیا"
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(payload.GetProperty("tokens").GetArrayLength() > 0);
        Assert.True(payload.GetProperty("statistics").TryGetProperty("tokenCount", out _));
        Assert.Equal("persian_standard-1.0.0", payload.GetProperty("pipelineVersion").GetString());

        Assert.Equal(1, _factory.Client.ProcessCalls);
    }

    [Theory]
    [InlineData("/api/v1/text/normalize")]
    [InlineData("/api/v1/text/tokenize")]
    [InlineData("/api/v1/text/statistics")]
    [InlineData("/api/v1/text/process")]
    public async Task Endpoints_RequireAuthentication(string path)
    {
        using var unauthenticated = _factory.CreateClient();

        var response = await unauthenticated.PostAsJsonAsync(path, new { text = "سلام" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("auth.unauthorized", payload.GetProperty("error").GetProperty("code").GetString());
        Assert.Equal(0, _factory.Client.NormalizeCalls + _factory.Client.TokenizeCalls +
            _factory.Client.StatisticsCalls + _factory.Client.ProcessCalls);
    }

    [Theory]
    [InlineData("/api/v1/text/normalize")]
    [InlineData("/api/v1/text/tokenize")]
    [InlineData("/api/v1/text/statistics")]
    [InlineData("/api/v1/text/process")]
    public async Task Endpoints_RejectEmptyTextBeforeCallingAi(string path)
    {
        var response = await _client.PostAsJsonAsync(path, new { text = "   " });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("validation.failed", payload.GetProperty("error").GetProperty("code").GetString());
        Assert.True(payload.GetProperty("error").GetProperty("details").TryGetProperty("Text", out _));
        Assert.Equal(0, _factory.Client.NormalizeCalls + _factory.Client.TokenizeCalls +
            _factory.Client.StatisticsCalls + _factory.Client.ProcessCalls);
    }

    [Fact]
    public async Task Endpoints_RejectOversizedTextBeforeCallingAi()
    {
        var text = new string('a', 100_001);

        var response = await _client.PostAsJsonAsync("/api/v1/text/normalize", new { text });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("validation.failed", payload.GetProperty("error").GetProperty("code").GetString());
        Assert.True(payload.GetProperty("error").GetProperty("details").TryGetProperty("Text", out _));
        Assert.Equal(0, _factory.Client.NormalizeCalls);
    }

    [Fact]
    public async Task Endpoints_RejectInvalidOptionsBeforeCallingAi()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/text/normalize", new
        {
            text = "سلام",
            options = new { digitPolicy = "roman" }
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("validation.failed", payload.GetProperty("error").GetProperty("code").GetString());
        Assert.True(payload.GetProperty("error").GetProperty("details").TryGetProperty("Options.DigitPolicy", out _));
        Assert.Equal(0, _factory.Client.NormalizeCalls);

        response = await _client.PostAsJsonAsync("/api/v1/text/normalize", new
        {
            text = "سلام",
            options = new { whitespaceMode = "keep" }
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(payload.GetProperty("error").GetProperty("details").TryGetProperty("Options.WhitespaceMode", out _));

        response = await _client.PostAsJsonAsync("/api/v1/text/statistics", new
        {
            text = "سلام",
            topWordsLimit = 0
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(payload.GetProperty("error").GetProperty("details").TryGetProperty("TopWordsLimit", out _));
        Assert.Equal(0, _factory.Client.StatisticsCalls);

        response = await _client.PostAsJsonAsync("/api/v1/text/statistics", new
        {
            text = "سلام",
            topWordsLimit = 101
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(payload.GetProperty("error").GetProperty("details").TryGetProperty("TopWordsLimit", out _));
    }

    [Fact]
    public async Task AiFailure_IsMappedTo502WithoutLeakingDetails()
    {
        _factory.Client.Failure = new ExternalServiceException("The AI service is unavailable.");

        var response = await _client.PostAsJsonAsync("/api/v1/text/normalize", new
        {
            text = "سلام"
        });

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);

        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("external_service.failed", body);
        Assert.DoesNotContain("service-secret-key", body);
        Assert.DoesNotContain("http://ai.test", body);
        Assert.Equal(1, _factory.Client.NormalizeCalls);
    }

    [Fact]
    public async Task HealthAi_ReturnsAvailablePayload()
    {
        var response = await _factory.CreateClient().GetAsync("/api/v1/health/ai");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(payload.GetProperty("available").GetBoolean());
        Assert.Equal("0.1.0", payload.GetProperty("serviceVersion").GetString());
        Assert.Equal("persian_standard-1.0.0", payload.GetProperty("pipelineVersion").GetString());
        Assert.True(payload.GetProperty("latencyMs").GetInt64() >= 0);

        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("service-secret-key", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("http://ai.test", body, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, _factory.Client.HealthCalls);
    }

    [Fact]
    public async Task HealthAi_Returns503WhenUnavailable()
    {
        _factory.Client.Health = new PersianAiHealth(false, Latency: TimeSpan.FromMilliseconds(5));

        var response = await _factory.CreateClient().GetAsync("/api/v1/health/ai");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);

        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(payload.GetProperty("available").GetBoolean());
        Assert.Null(payload.GetProperty("serviceVersion").GetString());
        Assert.Null(payload.GetProperty("pipelineVersion").GetString());
    }

    [Fact]
    public async Task OpenApi_ContainsTextRoutesAndAiHealth()
    {
        var response = await _factory.CreateClient().GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths").EnumerateObject()
            .ToDictionary(property => property.Name, property => property.Value, StringComparer.Ordinal);

        foreach (var path in new[]
        {
            "/api/v1/text/normalize",
            "/api/v1/text/tokenize",
            "/api/v1/text/statistics",
            "/api/v1/text/process",
            "/api/v1/health/ai"
        })
        {
            Assert.True(paths.ContainsKey(path), $"Missing path {path}.");
        }

        foreach (var path in new[]
        {
            "/api/v1/text/normalize",
            "/api/v1/text/tokenize",
            "/api/v1/text/statistics",
            "/api/v1/text/process"
        })
        {
            var operation = paths[path].GetProperty("post");
            Assert.False(string.IsNullOrWhiteSpace(operation.GetProperty("summary").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(operation.GetProperty("description").GetString()));
            var security = operation.GetProperty("security").EnumerateArray();
            Assert.Contains(security, requirement => requirement.TryGetProperty("Bearer", out _));
            var responses = operation.GetProperty("responses");
            Assert.True(responses.TryGetProperty("200", out _));
            Assert.True(responses.TryGetProperty("400", out _));
            Assert.True(responses.TryGetProperty("401", out _));
            Assert.True(responses.TryGetProperty("502", out _));
        }
    }
}
