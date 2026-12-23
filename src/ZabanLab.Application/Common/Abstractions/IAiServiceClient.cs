using ZabanLab.Application.Common.Models.Ai;

namespace ZabanLab.Application.Common.Abstractions;

/// <summary>
/// Contract for the independent Python FastAPI service.
/// The interface is ready; no inference is implemented in this solution.
/// </summary>
public interface IAiServiceClient
{
    Task<AiServiceHealth> CheckHealthAsync(CancellationToken cancellationToken = default);

    Task<AiAnalysisResult> AnalyzeTextAsync(AiAnalysisRequest request, CancellationToken cancellationToken = default);
}
