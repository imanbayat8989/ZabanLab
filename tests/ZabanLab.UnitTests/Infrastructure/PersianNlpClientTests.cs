using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Models.Ai;
using ZabanLab.Infrastructure.Options;
using ZabanLab.Infrastructure.Services;

namespace ZabanLab.UnitTests.Infrastructure;

public sealed class PersianNlpClientTests
{
    private const string ServiceKey = "service-secret-key-0123456789abcdef";
    private const string CorrelationId = "corr-test-123";

    [Fact]
    public async Task NormalizeAsync_SendsExpectedRequestHeadersAndDeserializesResponse()
    {
        var handler = new StubHandler((_, _) => JsonResponseTask(SampleJson.Normalize()));
        var (client, accessor) = CreateClient(handler);
        accessor.HttpContext!.Request.Headers.Authorization = "Bearer user-jwt-must-not-be-forwarded";

        var result = await client.NormalizeAsync(new PersianTextRequest(
            "كتاب هاي من ۱۲۳ تا است.",
            new PersianNlpOptions
            {
                DigitPolicy = "persian",
                RemoveDiacritics = true
            }));

        Assert.Equal("كتاب هاي من ۱۲۳ تا است.", result.OriginalText);
        Assert.Equal("کتاب‌های من ۱۲۳ تا است.", result.NormalizedText);
        Assert.Equal("persian_standard-1.0.0", result.PipelineVersion);
        Assert.Equal("0.1.0", result.ServiceVersion);
        Assert.Equal("hash-1", result.ConfigurationHash);
        Assert.Equal(["unicode_nfc", "arabic_yeh_kaf"], result.AppliedSteps);
        Assert.Equal("hazm", result.AppliedConfiguration.Tokenizer.Implementation);
        Assert.Equal("0.12.1", result.AppliedConfiguration.Tokenizer.Version);
        Assert.Equal("1", result.AppliedConfiguration.Tokenizer.AdapterVersion);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("http://ai.test/api/v1/normalize", request.Uri.ToString());
        Assert.Equal("Bearer " + ServiceKey, request.Header("Authorization"));
        Assert.Equal(CorrelationId, request.Header("X-Correlation-ID"));
        Assert.Equal("1", request.Header("X-AI-Contract-Version"));
        Assert.Contains("application/json", request.Header("Accept"));
        Assert.StartsWith("application/json", request.ContentType);
        Assert.DoesNotContain("user-jwt-must-not-be-forwarded", request.Body);
        Assert.DoesNotContain("user-jwt-must-not-be-forwarded", request.AllHeaderValues);

        using var body = JsonDocument.Parse(request.Body!);
        Assert.Equal("كتاب هاي من ۱۲۳ تا است.", body.RootElement.GetProperty("text").GetString());
        var options = body.RootElement.GetProperty("options");
        Assert.Equal("collapse", options.GetProperty("whitespaceMode").GetString());
        Assert.Equal("persian", options.GetProperty("digitPolicy").GetString());
        Assert.True(options.GetProperty("removeDiacritics").GetBoolean());
        Assert.False(options.GetProperty("removeTatweel").GetBoolean());
        Assert.False(options.GetProperty("removePunctuation").GetBoolean());
        Assert.False(options.GetProperty("removeStopWords").GetBoolean());
        Assert.False(options.GetProperty("lowercaseEnglish").GetBoolean());
    }

    [Fact]
    public async Task NormalizeAsync_SendsDefaultOptionsWhenOptionsAreNull()
    {
        var handler = new StubHandler((_, _) => JsonResponseTask(SampleJson.Normalize()));
        var (client, _) = CreateClient(handler);

        await client.NormalizeAsync(new PersianTextRequest("سلام"));

        using var body = JsonDocument.Parse(handler.Requests[0].Body!);
        var options = body.RootElement.GetProperty("options");
        Assert.Equal("collapse", options.GetProperty("whitespaceMode").GetString());
        Assert.Equal("preserve", options.GetProperty("digitPolicy").GetString());
        Assert.False(options.GetProperty("removeDiacritics").GetBoolean());
    }

    [Fact]
    public async Task TokenizeAsync_UsesTokenizeEndpointAndDeserializesTokens()
    {
        var handler = new StubHandler((_, _) => JsonResponseTask(SampleJson.Tokenize()));
        var (client, _) = CreateClient(handler);

        var result = await client.TokenizeAsync(new PersianTextRequest("سلام دنیا"));

        Assert.Equal("http://ai.test/api/v1/tokenize", handler.Requests[0].Uri.ToString());
        var token = Assert.Single(result.Tokens);
        Assert.Equal(0, token.Index);
        Assert.Equal("سلام", token.Text);
        Assert.Equal("word", token.Type);
        Assert.Equal(0, token.Start);
        Assert.Equal(4, token.End);
        using var body = JsonDocument.Parse(handler.Requests[0].Body!);
        Assert.False(body.RootElement.TryGetProperty("includeTopWords", out _));
        Assert.False(body.RootElement.TryGetProperty("topWordsLimit", out _));
    }

    [Fact]
    public async Task GetStatisticsAsync_UsesStatisticsEndpointAndSendsTopWordFields()
    {
        var handler = new StubHandler((_, _) => JsonResponseTask(SampleJson.Statistics()));
        var (client, _) = CreateClient(handler);

        var result = await client.GetStatisticsAsync(new PersianStatisticsRequest(
            "سلام دنیا",
            IncludeTopWords: true,
            TopWordsLimit: 5));

        Assert.Equal("http://ai.test/api/v1/statistics", handler.Requests[0].Uri.ToString());
        using var body = JsonDocument.Parse(handler.Requests[0].Body!);
        Assert.True(body.RootElement.GetProperty("includeTopWords").GetBoolean());
        Assert.Equal(5, body.RootElement.GetProperty("topWordsLimit").GetInt32());
        Assert.Equal(2, result.Statistics.TokenCount);
        Assert.Equal(2, result.Statistics.WordTokenCount);
        Assert.Equal(1, result.Statistics.ZwnjCount);
        Assert.Equal(2.5, result.Statistics.AverageWordLength);
        var topWord = Assert.Single(result.Statistics.TopWords);
        Assert.Equal("سلام", topWord.Text);
        Assert.Equal(1, topWord.Count);
    }

    [Fact]
    public async Task ProcessAsync_UsesProcessEndpointAndDeserializesTokensAndStatistics()
    {
        var handler = new StubHandler((_, _) => JsonResponseTask(SampleJson.Process()));
        var (client, _) = CreateClient(handler);

        var result = await client.ProcessAsync(new PersianTextRequest("سلام دنیا"));

        Assert.Equal("http://ai.test/api/v1/process", handler.Requests[0].Uri.ToString());
        Assert.Single(result.Tokens);
        Assert.Equal(2, result.Statistics.TokenCount);
        Assert.Equal("persian_standard-1.0.0", result.PipelineVersion);
    }

    [Fact]
    public async Task CorrelationId_IsGeneratedWhenNoHttpContextExists()
    {
        var handler = new StubHandler((_, _) => JsonResponseTask(SampleJson.Normalize()));
        var (client, _) = CreateClient(handler, traceId: null);

        await client.NormalizeAsync(new PersianTextRequest("سلام"));

        var correlationId = handler.Requests[0].Header("X-Correlation-ID");
        Assert.True(Guid.TryParseExact(correlationId, "N", out _));
    }

    [Fact]
    public async Task Retries_TransientStatuses_ThenSucceeds()
    {
        var handler = new StubHandler(
            (_, _) => JsonResponseTask("{}", HttpStatusCode.ServiceUnavailable),
            (_, _) => JsonResponseTask("{}", HttpStatusCode.BadGateway),
            (_, _) => JsonResponseTask(SampleJson.Normalize()));
        var (client, _) = CreateClient(handler);

        var result = await client.NormalizeAsync(new PersianTextRequest("سلام"));

        Assert.Equal("کتاب‌های من ۱۲۳ تا است.", result.NormalizedText);
        Assert.Equal(3, handler.Requests.Count);
        Assert.All(handler.Requests, request => Assert.Equal(request.Body, handler.Requests[0].Body));
        Assert.All(handler.Requests, request => Assert.Equal(CorrelationId, request.Header("X-Correlation-ID")));
    }

    [Fact]
    public async Task Retries_AreBounded()
    {
        var handler = new StubHandler(
            (_, _) => JsonResponseTask("{}", HttpStatusCode.ServiceUnavailable),
            (_, _) => JsonResponseTask("{}", HttpStatusCode.ServiceUnavailable),
            (_, _) => JsonResponseTask("{}", HttpStatusCode.ServiceUnavailable),
            (_, _) => JsonResponseTask("{}", HttpStatusCode.ServiceUnavailable));
        var (client, _) = CreateClient(handler);

        var exception = await Assert.ThrowsAsync<ExternalServiceException>(
            () => client.NormalizeAsync(new PersianTextRequest("سلام")));

        Assert.Equal("The AI service is unavailable.", exception.Message);
        Assert.Equal(3, handler.Requests.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.RequestEntityTooLarge)]
    [InlineData(HttpStatusCode.NotImplemented)]
    [InlineData(HttpStatusCode.HttpVersionNotSupported)]
    [InlineData(HttpStatusCode.UnprocessableEntity)]
    public async Task DoesNotRetry_PermanentFailures(HttpStatusCode statusCode)
    {
        var handler = new StubHandler((_, _) => JsonResponseTask(
            "{\"error\":{\"code\":\"request.validation_failed\",\"message\":\"secret payload\"}}",
            statusCode));
        var (client, _) = CreateClient(handler);

        var exception = await Assert.ThrowsAsync<ExternalServiceException>(
            () => client.NormalizeAsync(new PersianTextRequest("سلام")));

        Assert.Equal("The AI service is unavailable.", exception.Message);
        Assert.DoesNotContain(ServiceKey, exception.Message);
        Assert.DoesNotContain("http://ai.test", exception.Message);
        Assert.DoesNotContain("secret payload", exception.Message);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Retries_429_AndHonorsRetryAfter()
    {
        var handler = new StubHandler(
            async (_, _) =>
            {
                var response = await JsonResponseTask("{}", HttpStatusCode.TooManyRequests);
                response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.Zero);
                return response;
            },
            (_, _) => JsonResponseTask(SampleJson.Normalize()));
        var (client, _) = CreateClient(handler);

        var result = await client.NormalizeAsync(new PersianTextRequest("سلام"));

        Assert.Equal("کتاب‌های من ۱۲۳ تا است.", result.NormalizedText);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task Retries_TransportFailure_ThenSucceeds()
    {
        var handler = new StubHandler(
            (_, _) => Task.FromException<HttpResponseMessage>(new HttpRequestException("connection refused")),
            (_, _) => JsonResponseTask(SampleJson.Normalize()));
        var (client, _) = CreateClient(handler);

        var result = await client.NormalizeAsync(new PersianTextRequest("سلام"));

        Assert.Equal("کتاب‌های من ۱۲۳ تا است.", result.NormalizedText);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Theory]
    [InlineData("not-json")]
    [InlineData("{}")]
    [InlineData("{\"originalText\":\"a\",\"normalizedText\":\"b\",\"pipelineVersion\":\"\",\"configurationHash\":\"h\"}")]
    public async Task DoesNotRetry_InvalidResponse(string json)
    {
        var handler = new StubHandler((_, _) => JsonResponseTask(json));
        var (client, _) = CreateClient(handler);

        var exception = await Assert.ThrowsAsync<ExternalServiceException>(
            () => client.NormalizeAsync(new PersianTextRequest("سلام")));

        Assert.Equal("The AI service returned an invalid response.", exception.Message);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task OverallProcessingTimeout_ReturnsExternalServiceExceptionWithinDeadline()
    {
        var handler = new StubHandler(async (_, cancellationToken) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return JsonResponse(SampleJson.Normalize());
        });
        var (client, _) = CreateClient(
            handler,
            options: CreateOptions(processingTimeoutSeconds: 1));

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var exception = await Assert.ThrowsAsync<ExternalServiceException>(
            () => client.NormalizeAsync(new PersianTextRequest("سلام")));
        stopwatch.Stop();

        Assert.Equal("The AI service is unavailable.", exception.Message);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(3));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task StalledResponseBody_TimesOutAtOverallDeadline()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamContent(new StallingStream())
            }));
        var (client, _) = CreateClient(
            handler,
            options: CreateOptions(processingTimeoutSeconds: 1));

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var exception = await Assert.ThrowsAsync<ExternalServiceException>(
            () => client.NormalizeAsync(new PersianTextRequest("سلام")));
        stopwatch.Stop();

        Assert.Equal("The AI service is unavailable.", exception.Message);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(3));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task CallerCancellation_Propagates()
    {
        var handler = new StubHandler(async (_, cancellationToken) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return JsonResponse(SampleJson.Normalize());
        });
        var (client, _) = CreateClient(handler);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.NormalizeAsync(new PersianTextRequest("سلام"), cancellation.Token));
    }

    [Fact]
    public async Task ConcurrentRequests_DoNotShareCancellationState()
    {
        var handler = new SwitchingHandler(async (request, cancellationToken) =>
        {
            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            if (body.Contains("slow", StringComparison.Ordinal))
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }

            return JsonResponse(SampleJson.Normalize());
        });
        var (client, _) = CreateClient(
            handler,
            options: CreateOptions(processingTimeoutSeconds: 1));

        using var cancellation = new CancellationTokenSource();
        var slowTask = client.NormalizeAsync(
            new PersianTextRequest("slow"),
            cancellation.Token);
        var fastTask = client.NormalizeAsync(new PersianTextRequest("fast"));

        var fastResult = await fastTask.WaitAsync(TimeSpan.FromSeconds(2));
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => slowTask);
        Assert.Equal("کتاب‌های من ۱۲۳ تا است.", fastResult.NormalizedText);
        Assert.Equal(2, handler.Requests);
    }

    [Fact]
    public async Task RetryAfterDelay_DoesNotExtendPastOverallDeadline()
    {
        var handler = new StubHandler(async (_, _) =>
        {
            var response = JsonResponse("{}", HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(10));
            return response;
        });
        var (client, _) = CreateClient(
            handler,
            options: CreateOptions(processingTimeoutSeconds: 1, maxRetries: 5));

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var exception = await Assert.ThrowsAsync<ExternalServiceException>(
            () => client.NormalizeAsync(new PersianTextRequest("سلام")));
        stopwatch.Stop();

        Assert.Equal("The AI service is unavailable.", exception.Message);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(3));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task HealthCheck_ReturnsAvailableWithVersions()
    {
        var handler = new StubHandler((_, _) => JsonResponseTask(SampleJson.Ready()));
        var (client, _) = CreateClient(handler);

        var health = await client.CheckHealthAsync();

        Assert.True(health.IsAvailable);
        Assert.Equal("0.1.0", health.ServiceVersion);
        Assert.Equal("persian_standard-1.0.0", health.PipelineVersion);
        Assert.NotNull(health.Latency);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("http://ai.test/ready", request.Uri.ToString());
        Assert.Equal("Bearer " + ServiceKey, request.Header("Authorization"));
        Assert.Equal(CorrelationId, request.Header("X-Correlation-ID"));
    }

    [Fact]
    public async Task HealthCheck_ReturnsUnavailable_OnNonSuccess()
    {
        var handler = new StubHandler((_, _) => JsonResponseTask("{}", HttpStatusCode.ServiceUnavailable));
        var (client, _) = CreateClient(handler);

        var health = await client.CheckHealthAsync();

        Assert.False(health.IsAvailable);
        Assert.Null(health.ServiceVersion);
        Assert.Null(health.PipelineVersion);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task HealthCheck_ReturnsUnavailable_OnInvalidContract()
    {
        var handler = new StubHandler((_, _) => JsonResponseTask(
            "{\"status\":\"ready\",\"version\":\"0.1.0\",\"pipelineVersion\":\"persian_standard-1.0.0\",\"contractVersion\":2}"));
        var (client, _) = CreateClient(handler);

        var health = await client.CheckHealthAsync();

        Assert.False(health.IsAvailable);
    }

    [Fact]
    public async Task HealthCheck_ReturnsUnavailable_OnTransportFailure()
    {
        var handler = new StubHandler(
            (_, _) => Task.FromException<HttpResponseMessage>(new HttpRequestException("connection refused")));
        var (client, _) = CreateClient(handler);

        var health = await client.CheckHealthAsync();

        Assert.False(health.IsAvailable);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task HealthCheck_Timeout_IsBounded()
    {
        var handler = new StubHandler(async (_, cancellationToken) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
            return JsonResponse(SampleJson.Ready());
        });
        var (client, _) = CreateClient(
            handler,
            options: new AiServiceOptions
            {
                BaseUrl = "http://ai.test",
                ApiKey = ServiceKey,
                HealthTimeoutSeconds = 1,
                MaxRetries = 2,
                RetryBaseDelayMilliseconds = 1
            });

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var health = await client.CheckHealthAsync();
        stopwatch.Stop();

        Assert.False(health.IsAvailable);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(3));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task HealthCheck_CallerCancellation_Propagates()
    {
        var handler = new StubHandler(async (_, cancellationToken) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
            return JsonResponse(SampleJson.Ready());
        });
        var (client, _) = CreateClient(handler);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.CheckHealthAsync(cancellation.Token));
    }

    private static AiServiceOptions CreateOptions(
        int processingTimeoutSeconds = 5,
        int maxRetries = 2) =>
        new()
        {
            BaseUrl = "http://ai.test",
            ApiKey = ServiceKey,
            ProcessingTimeoutSeconds = processingTimeoutSeconds,
            MaxRetries = maxRetries,
            RetryBaseDelayMilliseconds = 1,
            HealthTimeoutSeconds = 1
        };

    private static (PersianNlpClient Client, HttpContextAccessor Accessor) CreateClient(
        HttpMessageHandler handler,
        AiServiceOptions? options = null,
        string? traceId = CorrelationId)
    {
        var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://ai.test/"),
            Timeout = Timeout.InfiniteTimeSpan
        };

        var accessor = new HttpContextAccessor();
        if (traceId is not null)
        {
            accessor.HttpContext = new DefaultHttpContext { TraceIdentifier = traceId };
        }

        var client = new PersianNlpClient(
            httpClient,
            Options.Create(options ?? CreateOptions()),
            NullLogger<PersianNlpClient>.Instance,
            accessor);

        return (client, accessor);
    }

    private static HttpResponseMessage JsonResponse(
        string json,
        HttpStatusCode statusCode = HttpStatusCode.OK) =>
        new(statusCode)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

    private static Task<HttpResponseMessage> JsonResponseTask(
        string json,
        HttpStatusCode statusCode = HttpStatusCode.OK) =>
        Task.FromResult(new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        });

    private sealed class SwitchingHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;
        private int _requests;

        public SwitchingHandler(
            Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        {
            _handler = handler;
        }

        public int Requests => Volatile.Read(ref _requests);

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _requests);
            return _handler(request, cancellationToken);
        }
    }

    private sealed class StallingStream : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();

        public override async ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return 0;
        }

        public override Task<int> ReadAsync(
            byte[] buffer,
            int offset,
            int count,
            CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override long Seek(long offset, SeekOrigin origin) =>
            throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Queue<Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>> _responses;

        public StubHandler(params Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>[] responses)
        {
            _responses = new Queue<Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>>(responses);
        }

        public List<CapturedRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken);

            var headers = request.Headers.ToDictionary(
                header => header.Key,
                header => header.Value.ToArray(),
                StringComparer.OrdinalIgnoreCase);

            Requests.Add(new CapturedRequest(
                request.Method,
                request.RequestUri!,
                headers,
                request.Content?.Headers.ContentType?.ToString(),
                body));

            if (_responses.Count == 0)
            {
                throw new InvalidOperationException("No response is configured for this request.");
            }

            return await _responses.Dequeue()(request, cancellationToken);
        }
    }

    private sealed record CapturedRequest(
        HttpMethod Method,
        Uri Uri,
        IReadOnlyDictionary<string, string[]> Headers,
        string? ContentType,
        string? Body)
    {
        public string Header(string name) =>
            Headers.TryGetValue(name, out var values) ? string.Join(",", values) : string.Empty;

        public string AllHeaderValues =>
            string.Join(";", Headers.SelectMany(header => header.Value));
    }

    private static class SampleJson
    {
        public static string Normalize() => JsonSerializer.Serialize(new
        {
            originalText = "كتاب هاي من ۱۲۳ تا است.",
            normalizedText = "کتاب‌های من ۱۲۳ تا است.",
            pipelineVersion = "persian_standard-1.0.0",
            serviceVersion = "0.1.0",
            configurationHash = "hash-1",
            appliedSteps = new[] { "unicode_nfc", "arabic_yeh_kaf" },
            appliedConfiguration = AppliedConfiguration()
        });

        public static string Tokenize() => JsonSerializer.Serialize(new
        {
            originalText = "سلام دنیا",
            normalizedText = "سلام دنیا",
            pipelineVersion = "persian_standard-1.0.0",
            serviceVersion = "0.1.0",
            configurationHash = "hash-1",
            appliedSteps = new[] { "unicode_nfc" },
            appliedConfiguration = AppliedConfiguration(),
            tokens = new[]
            {
                new { index = 0, text = "سلام", type = "word", start = 0, end = 4 }
            }
        });

        public static string Statistics() => JsonSerializer.Serialize(new
        {
            originalText = "سلام دنیا",
            normalizedText = "سلام دنیا",
            pipelineVersion = "persian_standard-1.0.0",
            serviceVersion = "0.1.0",
            configurationHash = "hash-1",
            appliedSteps = new[] { "unicode_nfc" },
            appliedConfiguration = AppliedConfiguration(),
            statistics = StatisticsPayload()
        });

        public static string Process() => JsonSerializer.Serialize(new
        {
            originalText = "سلام دنیا",
            normalizedText = "سلام دنیا",
            pipelineVersion = "persian_standard-1.0.0",
            serviceVersion = "0.1.0",
            configurationHash = "hash-1",
            appliedSteps = new[] { "unicode_nfc" },
            appliedConfiguration = AppliedConfiguration(),
            tokens = new[]
            {
                new { index = 0, text = "سلام", type = "word", start = 0, end = 4 }
            },
            statistics = StatisticsPayload()
        });

        public static string Ready() => JsonSerializer.Serialize(new
        {
            status = "ready",
            version = "0.1.0",
            pipelineVersion = "persian_standard-1.0.0",
            contractVersion = 1,
            checks = new Dictionary<string, string> { ["pipeline"] = "ok" }
        });

        private static object AppliedConfiguration() => new
        {
            normalization = new
            {
                whitespaceMode = "collapse",
                digitPolicy = "preserve",
                removeDiacritics = false,
                removeTatweel = false,
                removePunctuation = false,
                removeStopWords = false,
                lowercaseEnglish = false
            },
            tokenizer = new
            {
                implementation = "hazm",
                version = "0.12.1",
                adapterVersion = "1"
            }
        };

        private static object StatisticsPayload() => new
        {
            rawCharacterCount = 10,
            rawCharacterCountWithoutWhitespace = 9,
            rawUtf8ByteCount = 20,
            normalizedCharacterCount = 10,
            normalizedCharacterCountWithoutWhitespace = 9,
            normalizedUtf8ByteCount = 20,
            lineCount = 1,
            sentenceCount = 1,
            tokenCount = 2,
            wordTokenCount = 2,
            uniqueTokenCount = 2,
            uniqueWordCount = 2,
            averageWordLength = 2.5,
            punctuationTokenCount = 0,
            numberTokenCount = 0,
            urlTokenCount = 0,
            emailTokenCount = 0,
            mentionTokenCount = 0,
            hashtagTokenCount = 0,
            emojiTokenCount = 0,
            symbolTokenCount = 0,
            zwnjCount = 1,
            digitCount = 0,
            topWords = new[] { new { text = "سلام", count = 1 } }
        };
    }
}
