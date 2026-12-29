using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Common.Models.Ai;
using ZabanLab.Application.Modules.TextAnalysis.AnalysisRuns.CreateAnalysisRun;
using ZabanLab.Application.Modules.TextAnalysis.AnalysisRuns.GetAnalysisRun;
using ZabanLab.Application.Modules.TextAnalysis.AnalysisRuns.ListAnalysisResults;
using ZabanLab.Application.Modules.TextAnalysis.AnalysisRuns.ListAnalysisRuns;
using ZabanLab.Application.Modules.TextAnalysis.Contracts;
using ZabanLab.Shared.Contracts;

namespace ZabanLab.Api.Endpoints;

/// <summary>
/// Analysis run routes for Published dataset versions. Handlers enforce project
/// membership, role, version state and pagination rules.
/// </summary>
public static class AnalysisRunEndpoints
{
    public static RouteGroupBuilder MapAnalysisRunEndpoints(this RouteGroupBuilder group)
    {
        var runs = group
            .MapGroup("/projects/{projectId:guid}/datasets/{datasetId:guid}/versions/{versionNumber:int}/analysis-runs")
            .WithTags("Analysis Runs");

        runs.MapPost("/", async (
                Guid projectId,
                Guid datasetId,
                int versionNumber,
                CreateAnalysisRunRequest? request,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var run = await sender.SendAsync(
                    new CreateAnalysisRunCommand(
                        projectId,
                        datasetId,
                        versionNumber,
                        request?.AnalysisType,
                        request?.Options),
                    cancellationToken);

                return Results.Accepted(
                    $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/analysis-runs/{run.Id}",
                    run);
            })
            .RequireAuthorization()
            .WithName("CreateAnalysisRun")
            .WithSummary("Requests asynchronous analysis of a Published dataset version.")
            .WithDescription(
                "Administrators, project Owners and project Collaborators can request analysis of a " +
                "Published version. Draft, Discarded and empty versions return 409. Only the " +
                "TextPreprocessing analysis type is supported. The run is stored as Pending and " +
                "processed by the background worker. A second active run with the same configuration is " +
                "rejected with 409.")
            .Produces<AnalysisRunDto>(StatusCodes.Status202Accepted)
            .Produces<ApiResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiResponse>(StatusCodes.Status409Conflict);

        runs.MapGet("/", async (
                Guid projectId,
                Guid datasetId,
                int versionNumber,
                int? page,
                int? pageSize,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var result = await sender.SendAsync(
                    new ListAnalysisRunsQuery(
                        projectId,
                        datasetId,
                        versionNumber,
                        page ?? 1,
                        pageSize ?? 20),
                    cancellationToken);

                return Results.Ok(result);
            })
            .RequireAuthorization()
            .WithName("ListAnalysisRuns")
            .WithSummary("Lists analysis runs of one Published dataset version.")
            .WithDescription(
                "Administrators and project members can list analysis runs. Non-Published versions " +
                "return 404, matching the Published-only analysis visibility rules. Results are paged " +
                "newest first.")
            .Produces<PagedResult<AnalysisRunSummaryDto>>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound);

        runs.MapGet("/{runId:guid}", async (
                Guid projectId,
                Guid datasetId,
                int versionNumber,
                Guid runId,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var run = await sender.SendAsync(
                    new GetAnalysisRunQuery(projectId, datasetId, versionNumber, runId),
                    cancellationToken);

                return Results.Ok(run);
            })
            .RequireAuthorization()
            .WithName("GetAnalysisRun")
            .WithSummary("Returns one analysis run with lifecycle status and output summary.")
            .WithDescription(
                "Administrators and project members can read a run of a Published version. The run " +
                "must belong to that version. Failed runs expose a stable error code and a safe " +
                "message without internal details or document text.")
            .Produces<AnalysisRunDto>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound);

        runs.MapGet("/{runId:guid}/results", async (
                Guid projectId,
                Guid datasetId,
                int versionNumber,
                Guid runId,
                int? page,
                int? pageSize,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var result = await sender.SendAsync(
                    new ListAnalysisResultsQuery(
                        projectId,
                        datasetId,
                        versionNumber,
                        runId,
                        page ?? 1,
                        pageSize ?? 20),
                    cancellationToken);

                return Results.Ok(result);
            })
            .RequireAuthorization()
            .WithName("ListAnalysisResults")
            .WithSummary("Returns paginated per-document analysis results of one run.")
            .WithDescription(
                "Administrators and project members can read persisted per-document summaries of a " +
                "run of a Published version. Results are ordered by document order and paged. Full " +
                "normalized text and token arrays are not stored or returned.")
            .Produces<PagedResult<AnalysisDocumentResultDto>>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound);

        return runs;
    }
}

/// <summary>Body of <c>POST /api/v1/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/analysis-runs</c>.</summary>
public sealed record CreateAnalysisRunRequest(
    string? AnalysisType,
    PersianNlpOptions? Options);
