using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Models.Ai;
using ZabanLab.Infrastructure.Options;

namespace ZabanLab.Infrastructure.Services;

/// <summary>
/// HTTP client for the Python FastAPI service. The service does not exist yet; the contract
/// is ready and every failure is converted to <see cref="ExternalServiceException"/>.
/// </summary>
public sealed class AiServiceClient : IAiServiceClient
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _httpClient;
    private readonly AiServiceOptions _options;
    private readonly ILogger<AiServiceClient> _logger;

    public AiServiceClient(HttpClient httpClient, IOptions<AiServiceOptions> options, ILogger<AiServiceClient> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<AiServiceHealth> CheckHealthAsync(CancellationToken cancellationToken = default)
    {
        var stopwatch = Stopwatch.StartNew();

        try
        {
            using var request = CreateRequest(HttpMethod.Get, "health");
            using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            stopwatch.Stop();

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("AI service health check returned {StatusCode}.", (int)response.StatusCode);
                return new AiServiceHealth(false, Latency: stopwatch.Elapsed);
            }

            var payload = await response.Content
                .ReadFromJsonAsync<AiHealthPayload>(SerializerOptions, cancellationToken)
                .ConfigureAwait(false);

            return new AiServiceHealth(true, payload?.Version, stopwatch.Elapsed);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            _logger.LogWarning(exception, "AI service health check failed.");
            return new AiServiceHealth(false, Latency: stopwatch.Elapsed);
        }
    }

    public async Task<AiAnalysisResult> AnalyzeTextAsync(
        AiAnalysisRequest request,
        CancellationToken cancellationToken = default)
    {
        try
        {
            using var httpRequest = CreateRequest(HttpMethod.Post, "api/v1/analyze");
            httpRequest.Content = JsonContent.Create(request, options: SerializerOptions);

            using var response = await _httpClient.SendAsync(httpRequest, cancellationToken).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                _logger.LogWarning(
                    "AI service analysis failed with {StatusCode}: {Body}",
                    (int)response.StatusCode,
                    body);
                throw new ExternalServiceException($"The AI service returned {(int)response.StatusCode}.");
            }

            var payload = await response.Content
                .ReadFromJsonAsync<AiAnalysisPayload>(SerializerOptions, cancellationToken)
                .ConfigureAwait(false)
                ?? throw new ExternalServiceException("The AI service returned an empty response.");

            return new AiAnalysisResult(
                payload.Label,
                payload.Confidence,
                payload.ModelName,
                payload.ModelVersion,
                payload.Scores);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            throw new ExternalServiceException("The AI service is not reachable.", exception);
        }
    }

    private HttpRequestMessage CreateRequest(HttpMethod method, string relativeUri)
    {
        var request = new HttpRequestMessage(method, new Uri(new Uri(EnsureTrailingSlash(_options.BaseUrl)), relativeUri));

        if (!string.IsNullOrWhiteSpace(_options.ApiKey))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);
        }

        return request;
    }

    private static string EnsureTrailingSlash(string value) =>
        value.EndsWith('/') ? value : value + "/";

    private sealed record AiHealthPayload(string? Status, string? Version);

    private sealed record AiAnalysisPayload(
        string Label,
        decimal Confidence,
        string ModelName,
        string? ModelVersion,
        IReadOnlyDictionary<string, decimal>? Scores);
}
