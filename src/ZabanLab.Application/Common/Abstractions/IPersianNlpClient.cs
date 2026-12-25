using ZabanLab.Application.Common.Models.Ai;

namespace ZabanLab.Application.Common.Abstractions;

/// <summary>
/// Contract for the Persian NLP operations provided by the Python AI service.
/// The implementation lives in Infrastructure and uses a typed HttpClient.
/// </summary>
public interface IPersianNlpClient
{
    Task<PersianNormalizeResult> NormalizeAsync(
        PersianTextRequest request,
        CancellationToken cancellationToken = default);

    Task<PersianTokenizeResult> TokenizeAsync(
        PersianTextRequest request,
        CancellationToken cancellationToken = default);

    Task<PersianStatisticsResult> GetStatisticsAsync(
        PersianStatisticsRequest request,
        CancellationToken cancellationToken = default);

    Task<PersianProcessResult> ProcessAsync(
        PersianTextRequest request,
        CancellationToken cancellationToken = default);

    Task<PersianAiHealth> CheckHealthAsync(
        CancellationToken cancellationToken = default);
}
