using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Common.Models.Ai;
using ZabanLab.Application.Modules.TextAnalysis.GetTextStatistics;
using ZabanLab.Application.Modules.TextAnalysis.NormalizeText;
using ZabanLab.Application.Modules.TextAnalysis.ProcessText;
using ZabanLab.Application.Modules.TextAnalysis.TokenizeText;
using ZabanLab.Shared.Contracts;

namespace ZabanLab.Api.Endpoints;

/// <summary>
/// Stateless Persian text-processing routes. They call the Python AI service and never
/// store text or results.
/// </summary>
public static class TextAnalysisEndpoints
{
    public static RouteGroupBuilder MapTextAnalysisEndpoints(this RouteGroupBuilder group)
    {
        var text = group.MapGroup("/text").WithTags("Text Analysis");

        text.MapPost("/normalize", async (
                PersianTextRequest request,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var result = await sender.SendAsync(
                    new NormalizeTextCommand(request.Text, request.Options),
                    cancellationToken);

                return Results.Ok(result);
            })
            .RequireAuthorization()
            .WithName("NormalizePersianText")
            .WithSummary("Normalizes Persian text with the approved policy.")
            .WithDescription(
                "Stateless text processing. Applies NFC, Arabic Yeh/Kaf mapping and whitespace " +
                "normalization by default. Optional destructive transformations are independent and " +
                "off by default. Requires authentication. Input and results are not stored.")
            .Produces<PersianNormalizeResult>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status502BadGateway);

        text.MapPost("/tokenize", async (
                PersianTextRequest request,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var result = await sender.SendAsync(
                    new TokenizeTextCommand(request.Text, request.Options),
                    cancellationToken);

                return Results.Ok(result);
            })
            .RequireAuthorization()
            .WithName("TokenizePersianText")
            .WithSummary("Normalizes and tokenizes Persian text.")
            .WithDescription(
                "Stateless text processing. Returns normalized text and tokens with Unicode " +
                "code-point offsets. Requires authentication. Input and results are not stored.")
            .Produces<PersianTokenizeResult>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status502BadGateway);

        text.MapPost("/statistics", async (
                PersianStatisticsRequest request,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var result = await sender.SendAsync(
                    new GetTextStatisticsQuery(
                        request.Text,
                        request.Options,
                        request.IncludeTopWords,
                        request.TopWordsLimit),
                    cancellationToken);

                return Results.Ok(result);
            })
            .RequireAuthorization()
            .WithName("GetPersianTextStatistics")
            .WithSummary("Returns basic statistics for Persian text.")
            .WithDescription(
                "Stateless text processing. Counts use Unicode code points. Optional top words " +
                "are available only when requested. Requires authentication. Input and results " +
                "are not stored.")
            .Produces<PersianStatisticsResult>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status502BadGateway);

        text.MapPost("/process", async (
                PersianTextRequest request,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var result = await sender.SendAsync(
                    new ProcessTextCommand(request.Text, request.Options),
                    cancellationToken);

                return Results.Ok(result);
            })
            .RequireAuthorization()
            .WithName("ProcessPersianText")
            .WithSummary("Runs the unified Persian NLP pipeline.")
            .WithDescription(
                "Stateless text processing. Returns normalized text, tokens, statistics and " +
                "pipeline metadata. Requires authentication. Input and results are not stored.")
            .Produces<PersianProcessResult>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status502BadGateway);

        return text;
    }
}
