using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Models.Ai;
using ZabanLab.Infrastructure.Options;

namespace ZabanLab.Infrastructure.Services;

/// <summary>
/// Typed HTTP client for the stateless Python Persian NLP service.
/// </summary>
public sealed class PersianNlpClient : IPersianNlpClient
{
    internal const string ContractVersion = "1";
    private const string UnavailableMessage = "The AI service is unavailable.";
    private const string InvalidResponseMessage = "The AI service returned an invalid response.";

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _httpClient;
    private readonly AiServiceOptions _options;
    private readonly ILogger<PersianNlpClient> _logger;
    private readonly IHttpContextAccessor _httpContextAccessor;

    public PersianNlpClient(
        HttpClient httpClient,
        IOptions<AiServiceOptions> options,
        ILogger<PersianNlpClient> logger,
        IHttpContextAccessor httpContextAccessor)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;
        _httpContextAccessor = httpContextAccessor;
    }

    internal HttpClient HttpClient => _httpClient;

    public Task<PersianNormalizeResult> NormalizeAsync(
        PersianTextRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var payload = request.Options is null
            ? request with { Options = new PersianNlpOptions() }
            : request;

        return SendAsync<PersianNormalizeResult>(
            HttpMethod.Post,
            "api/v1/normalize",
            payload,
            IsValidNormalizeResult,
            cancellationToken);
    }

    public Task<PersianTokenizeResult> TokenizeAsync(
        PersianTextRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var payload = request.Options is null
            ? request with { Options = new PersianNlpOptions() }
            : request;

        return SendAsync<PersianTokenizeResult>(
            HttpMethod.Post,
            "api/v1/tokenize",
            payload,
            IsValidTokenizeResult,
            cancellationToken);
    }

    public Task<PersianStatisticsResult> GetStatisticsAsync(
        PersianStatisticsRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var payload = request.Options is null
            ? request with { Options = new PersianNlpOptions() }
            : request;

        return SendAsync<PersianStatisticsResult>(
            HttpMethod.Post,
            "api/v1/statistics",
            payload,
            IsValidStatisticsResult,
            cancellationToken);
    }

    public Task<PersianProcessResult> ProcessAsync(
        PersianTextRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var payload = request.Options is null
            ? request with { Options = new PersianNlpOptions() }
            : request;

        return SendAsync<PersianProcessResult>(
            HttpMethod.Post,
            "api/v1/process",
            payload,
            IsValidProcessResult,
            cancellationToken);
    }

    public async Task<PersianAiHealth> CheckHealthAsync(
        CancellationToken cancellationToken = default)
    {
        var stopwatch = Stopwatch.StartNew();
        var correlationId = ResolveCorrelationId();

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(
                TimeSpan.FromSeconds(Math.Max(1, _options.HealthTimeoutSeconds)));

            using var request = CreateRequest(HttpMethod.Get, "ready", correlationId);
            using var response = await _httpClient.SendAsync(
                    request,
                    HttpCompletionOption.ResponseHeadersRead,
                    timeoutCts.Token)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning(
                    "AI service health check returned {StatusCode}. CorrelationId: {CorrelationId}",
                    (int)response.StatusCode,
                    correlationId);
                return new PersianAiHealth(false, Latency: stopwatch.Elapsed);
            }

            var payload = await response.Content
                .ReadFromJsonAsync<AiReadyPayload>(SerializerOptions, timeoutCts.Token)
                .ConfigureAwait(false);

            if (payload is null
                || !string.Equals(payload.Status, "ready", StringComparison.OrdinalIgnoreCase)
                || payload.ContractVersion != 1
                || string.IsNullOrWhiteSpace(payload.PipelineVersion))
            {
                _logger.LogWarning(
                    "AI service health check returned an invalid response. CorrelationId: {CorrelationId}",
                    correlationId);
                return new PersianAiHealth(false, Latency: stopwatch.Elapsed);
            }

            return new PersianAiHealth(
                true,
                payload.Version,
                payload.PipelineVersion,
                stopwatch.Elapsed);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (exception is HttpRequestException
            or OperationCanceledException
            or JsonException
            or NotSupportedException)
        {
            _logger.LogWarning(
                exception,
                "AI service health check failed. CorrelationId: {CorrelationId}",
                correlationId);
            return new PersianAiHealth(false, Latency: stopwatch.Elapsed);
        }
    }

    private async Task<TResponse> SendAsync<TResponse>(
        HttpMethod method,
        string relativeUri,
        object payload,
        Func<TResponse, bool> validate,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(payload);

        var correlationId = ResolveCorrelationId();
        var body = JsonSerializer.SerializeToUtf8Bytes(payload, SerializerOptions);
        var maxRetries = Math.Clamp(_options.MaxRetries, 0, 5);

        for (var attempt = 0; ; attempt++)
        {
            using var request = CreateRequest(method, relativeUri, correlationId);
            request.Content = new ByteArrayContent(body);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json")
            {
                CharSet = "utf-8"
            };

            try
            {
                using var response = await _httpClient.SendAsync(
                        request,
                        HttpCompletionOption.ResponseHeadersRead,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (response.IsSuccessStatusCode)
                {
                    TResponse? result;
                    try
                    {
                        result = await response.Content
                            .ReadFromJsonAsync<TResponse>(SerializerOptions, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    catch (JsonException exception)
                    {
                        _logger.LogWarning(
                            exception,
                            "AI service returned invalid JSON for {Path}. CorrelationId: {CorrelationId}",
                            relativeUri,
                            correlationId);
                        throw new ExternalServiceException(InvalidResponseMessage);
                    }
                    catch (NotSupportedException exception)
                    {
                        _logger.LogWarning(
                            exception,
                            "AI service returned an unsupported response for {Path}. CorrelationId: {CorrelationId}",
                            relativeUri,
                            correlationId);
                        throw new ExternalServiceException(InvalidResponseMessage);
                    }

                    if (result is null || !validate(result))
                    {
                        _logger.LogWarning(
                            "AI service returned an invalid response contract for {Path}. CorrelationId: {CorrelationId}",
                            relativeUri,
                            correlationId);
                        throw new ExternalServiceException(InvalidResponseMessage);
                    }

                    return result;
                }

                var retryable = IsRetryableStatus(response.StatusCode);
                if (retryable && attempt < maxRetries)
                {
                    var delay = GetRetryDelay(response, attempt);
                    _logger.LogWarning(
                        "AI service returned {StatusCode} for {Path}; retrying attempt {Attempt}/{MaxAttempts}. CorrelationId: {CorrelationId}",
                        (int)response.StatusCode,
                        relativeUri,
                        attempt + 2,
                        maxRetries + 1,
                        correlationId);

                    await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                _logger.LogWarning(
                    "AI service returned {StatusCode} for {Path}. CorrelationId: {CorrelationId}",
                    (int)response.StatusCode,
                    relativeUri,
                    correlationId);
                throw new ExternalServiceException(UnavailableMessage);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException exception)
            {
                _logger.LogWarning(
                    exception,
                    "AI service request timed out for {Path}. CorrelationId: {CorrelationId}",
                    relativeUri,
                    correlationId);
                throw new ExternalServiceException(UnavailableMessage);
            }
            catch (HttpRequestException exception)
            {
                if (attempt < maxRetries)
                {
                    var delay = TimeSpan.FromMilliseconds(
                        Math.Max(1, _options.RetryBaseDelayMilliseconds) *
                        (int)Math.Pow(2, attempt));
                    _logger.LogWarning(
                        exception,
                        "AI service request failed for {Path}; retrying attempt {Attempt}/{MaxAttempts}. CorrelationId: {CorrelationId}",
                        relativeUri,
                        attempt + 2,
                        maxRetries + 1,
                        correlationId);

                    await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                _logger.LogWarning(
                    exception,
                    "AI service request failed for {Path}. CorrelationId: {CorrelationId}",
                    relativeUri,
                    correlationId);
                throw new ExternalServiceException(UnavailableMessage);
            }
        }
    }

    private HttpRequestMessage CreateRequest(
        HttpMethod method,
        string relativeUri,
        string correlationId)
    {
        var request = new HttpRequestMessage(method, relativeUri);

        request.Headers.Accept.Add(
            new MediaTypeWithQualityHeaderValue("application/json"));

        if (!string.IsNullOrWhiteSpace(_options.ApiKey))
        {
            request.Headers.Authorization =
                new AuthenticationHeaderValue("Bearer", _options.ApiKey);
        }

        request.Headers.TryAddWithoutValidation("X-Correlation-ID", correlationId);
        request.Headers.TryAddWithoutValidation("X-AI-Contract-Version", ContractVersion);

        return request;
    }

    private string ResolveCorrelationId()
    {
        var httpContext = _httpContextAccessor.HttpContext;
        if (httpContext is not null)
        {
            if (!string.IsNullOrWhiteSpace(httpContext.TraceIdentifier))
            {
                return httpContext.TraceIdentifier;
            }

            if (httpContext.Request.Headers.TryGetValue("X-Correlation-ID", out var value)
                && !string.IsNullOrWhiteSpace(value))
            {
                return value.ToString();
            }
        }

        return Guid.NewGuid().ToString("N");
    }

    private static bool IsRetryableStatus(HttpStatusCode statusCode) =>
        statusCode == HttpStatusCode.RequestTimeout
        || statusCode == HttpStatusCode.TooManyRequests
        || (int)statusCode >= 500;

    private TimeSpan GetRetryDelay(HttpResponseMessage response, int attempt)
    {
        if (response.Headers.RetryAfter is { } retryAfter)
        {
            TimeSpan? delay = retryAfter.Delta;
            if (delay is null && retryAfter.Date is { } date)
            {
                delay = date - DateTimeOffset.UtcNow;
            }

            if (delay is { } value && value > TimeSpan.Zero)
            {
                return value > TimeSpan.FromSeconds(5)
                    ? TimeSpan.FromSeconds(5)
                    : value;
            }
        }

        var baseMilliseconds = Math.Max(1, _options.RetryBaseDelayMilliseconds);
        var milliseconds = baseMilliseconds * (int)Math.Pow(2, attempt) + Random.Shared.Next(0, 25);
        return TimeSpan.FromMilliseconds(milliseconds);
    }

    private static bool HasValidBase(
        string? originalText,
        string? normalizedText,
        string? pipelineVersion,
        string? configurationHash,
        IReadOnlyList<string>? appliedSteps,
        PersianAppliedConfiguration? appliedConfiguration) =>
        originalText is not null
        && normalizedText is not null
        && !string.IsNullOrWhiteSpace(pipelineVersion)
        && !string.IsNullOrWhiteSpace(configurationHash)
        && appliedSteps is not null
        && appliedConfiguration is not null
        && appliedConfiguration.Normalization is not null
        && appliedConfiguration.Tokenizer is not null;

    private static bool IsValidNormalizeResult(PersianNormalizeResult result) =>
        result is not null
        && HasValidBase(
            result.OriginalText,
            result.NormalizedText,
            result.PipelineVersion,
            result.ConfigurationHash,
            result.AppliedSteps,
            result.AppliedConfiguration);

    private static bool IsValidTokenizeResult(PersianTokenizeResult result) =>
        result is not null
        && HasValidBase(
            result.OriginalText,
            result.NormalizedText,
            result.PipelineVersion,
            result.ConfigurationHash,
            result.AppliedSteps,
            result.AppliedConfiguration)
        && result.Tokens is not null;

    private static bool IsValidStatisticsResult(PersianStatisticsResult result) =>
        result is not null
        && HasValidBase(
            result.OriginalText,
            result.NormalizedText,
            result.PipelineVersion,
            result.ConfigurationHash,
            result.AppliedSteps,
            result.AppliedConfiguration)
        && result.Statistics is not null
        && result.Statistics.TopWords is not null;

    private static bool IsValidProcessResult(PersianProcessResult result) =>
        result is not null
        && HasValidBase(
            result.OriginalText,
            result.NormalizedText,
            result.PipelineVersion,
            result.ConfigurationHash,
            result.AppliedSteps,
            result.AppliedConfiguration)
        && result.Tokens is not null
        && result.Statistics is not null
        && result.Statistics.TopWords is not null;

    private sealed record AiReadyPayload(
        string? Status,
        string? Version,
        string? PipelineVersion,
        int ContractVersion);
}
