using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.Datasets.Versions.CreateDatasetVersion;
using ZabanLab.Application.Modules.Datasets.Versions.DiscardDatasetVersion;
using ZabanLab.Application.Modules.Datasets.Versions.GetDatasetValidationRun;
using ZabanLab.Application.Modules.Datasets.Versions.GetDatasetVersion;
using ZabanLab.Application.Modules.Datasets.Versions.ListDatasetValidationRuns;
using ZabanLab.Application.Modules.Datasets.Versions.ListDatasetVersions;
using ZabanLab.Application.Modules.Datasets.Versions.PublishDatasetVersion;
using ZabanLab.Application.Modules.Datasets.Versions.UpdateDatasetVersion;
using ZabanLab.Application.Modules.Datasets.Versions.ValidateDatasetVersion;
using ZabanLab.Shared.Contracts;

namespace ZabanLab.Api.Endpoints;

/// <summary>
/// Dataset version, validation and publish routes. All state and permission checks run in handlers.
/// </summary>
public static class DatasetVersionEndpoints
{
    public static RouteGroupBuilder MapDatasetVersionEndpoints(this RouteGroupBuilder group)
    {
        var versions = group
            .MapGroup("/projects/{projectId:guid}/datasets/{datasetId:guid}/versions")
            .WithTags("Dataset Versions");

        versions.MapGet("/", async (
                Guid projectId,
                Guid datasetId,
                int? page,
                int? pageSize,
                string? status,
                bool? includeDeleted,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var result = await sender.SendAsync(
                    new ListDatasetVersionsQuery(
                        projectId,
                        datasetId,
                        page ?? 1,
                        pageSize ?? 20,
                        status,
                        includeDeleted ?? false),
                    cancellationToken);

                return Results.Ok(result);
            })
            .RequireAuthorization()
            .WithName("ListDatasetVersions")
            .WithSummary("Lists versions of one dataset.")
            .WithDescription(
                "Administrators and project members can read version history. Project Viewers see " +
                "Published versions only; Draft and Discarded versions are omitted. includeDeleted=true " +
                "is administrator-only. Filter with status Draft, Published or Discarded.")
            .Produces<PagedResult<DatasetVersionDto>>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound);

        versions.MapPost("/", async (
                Guid projectId,
                Guid datasetId,
                CreateDatasetVersionRequest? request,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var version = await sender.SendAsync(
                    new CreateDatasetVersionCommand(
                        projectId,
                        datasetId,
                        request?.Description,
                        request?.Source,
                        request?.License,
                        request?.SourceUrl,
                        request?.Citation),
                    cancellationToken);

                return Results.Created(
                    $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/{version.VersionNumber}",
                    version);
            })
            .RequireAuthorization()
            .WithName("CreateDatasetVersion")
            .WithSummary("Creates the next Draft version of a dataset.")
            .WithDescription(
                "Administrators, project Owners and project Collaborators can create a new Draft " +
                "version while the project is writable. The dataset must be Draft or Active and " +
                "must not already have a Draft version. Version numbers are monotonic and never reused. " +
                "Omitted metadata is inherited from the latest Published version when available.")
            .Produces<DatasetVersionDto>(StatusCodes.Status201Created)
            .Produces<ApiResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiResponse>(StatusCodes.Status409Conflict);

        versions.MapGet("/{versionNumber:int}", async (
                Guid projectId,
                Guid datasetId,
                int versionNumber,
                bool? includeDeleted,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var version = await sender.SendAsync(
                    new GetDatasetVersionQuery(projectId, datasetId, versionNumber, includeDeleted ?? false),
                    cancellationToken);

                return Results.Ok(version);
            })
            .RequireAuthorization()
            .WithName("GetDatasetVersion")
            .WithSummary("Returns one dataset version with live document and asset counts.")
            .WithDescription(
                "Administrators and project members can read version metadata. Viewers receive 403 " +
                "for Draft or Discarded versions. includeDeleted=true is administrator-only.")
            .Produces<DatasetVersionDto>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound);

        versions.MapPut("/{versionNumber:int}", async (
                Guid projectId,
                Guid datasetId,
                int versionNumber,
                UpdateDatasetVersionRequest request,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var version = await sender.SendAsync(
                    new UpdateDatasetVersionCommand(
                        projectId,
                        datasetId,
                        versionNumber,
                        request.Description,
                        request.Source,
                        request.License,
                        request.SourceUrl,
                        request.Citation),
                    cancellationToken);

                return Results.Ok(version);
            })
            .RequireAuthorization()
            .WithName("UpdateDatasetVersion")
            .WithSummary("Replaces provenance metadata of a Draft version.")
            .WithDescription(
                "Administrators, project Owners and project Collaborators can edit Draft version " +
                "metadata while the project is writable. ContentRevision increases by one only when " +
                "a trimmed stored value changes; an unchanged request leaves the revision unchanged. " +
                "Published and Discarded versions are immutable and return 409.")
            .Produces<DatasetVersionDto>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiResponse>(StatusCodes.Status409Conflict);

        versions.MapPost("/{versionNumber:int}/discard", async (
                Guid projectId,
                Guid datasetId,
                int versionNumber,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var version = await sender.SendAsync(
                    new DiscardDatasetVersionCommand(projectId, datasetId, versionNumber),
                    cancellationToken);

                return Results.Ok(version);
            })
            .RequireAuthorization()
            .WithName("DiscardDatasetVersion")
            .WithSummary("Discards a Draft version.")
            .WithDescription(
                "Administrators, project Owners and project Collaborators can discard a Draft version " +
                "while the project is writable. Discarded content stays as immutable history and its " +
                "number is never reused. Published and Discarded versions return 409.")
            .Produces<DatasetVersionDto>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiResponse>(StatusCodes.Status409Conflict);

        versions.MapPost("/{versionNumber:int}/publish", async (
                Guid projectId,
                Guid datasetId,
                int versionNumber,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var version = await sender.SendAsync(
                    new PublishDatasetVersionCommand(projectId, datasetId, versionNumber),
                    cancellationToken);

                return Results.Ok(version);
            })
            .RequireAuthorization()
            .WithName("PublishDatasetVersion")
            .WithSummary("Publishes a Draft version.")
            .WithDescription(
                "Only project Owners and Administrators can publish a Draft version while the project " +
                "is writable. The latest validation run must be Passed with zero errors at the exact " +
                "current ContentRevision, and the version must contain at least one document. " +
                "Publishing freezes the version and does not change ContentRevision.")
            .Produces<DatasetVersionDto>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiResponse>(StatusCodes.Status409Conflict);

        var validation = group
            .MapGroup("/projects/{projectId:guid}/datasets/{datasetId:guid}/versions/{versionNumber:int}")
            .WithTags("Dataset Validation");

        validation.MapPost("/validate", async (
                Guid projectId,
                Guid datasetId,
                int versionNumber,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var run = await sender.SendAsync(
                    new ValidateDatasetVersionCommand(projectId, datasetId, versionNumber),
                    cancellationToken);

                return Results.Created(
                    $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/validation-runs/{run.Id}",
                    run);
            })
            .RequireAuthorization()
            .WithName("ValidateDatasetVersion")
            .WithSummary("Runs synchronous validation on a Draft version.")
            .WithDescription(
                "Administrators, project Owners and project Collaborators can validate a Draft version " +
                "while the project is writable. Validation stores an immutable run bound to the current " +
                "ContentRevision and never changes corpus content.")
            .Produces<DatasetValidationRunDto>(StatusCodes.Status201Created)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiResponse>(StatusCodes.Status409Conflict);

        validation.MapGet("/validation-runs", async (
                Guid projectId,
                Guid datasetId,
                int versionNumber,
                int? page,
                int? pageSize,
                bool? includeDeleted,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var result = await sender.SendAsync(
                    new ListDatasetValidationRunsQuery(
                        projectId,
                        datasetId,
                        versionNumber,
                        page ?? 1,
                        pageSize ?? 20,
                        includeDeleted ?? false),
                    cancellationToken);

                return Results.Ok(result);
            })
            .RequireAuthorization()
            .WithName("ListDatasetValidationRuns")
            .WithSummary("Lists validation runs of one version.")
            .WithDescription(
                "Administrators and project members can read validation history. Viewers receive 403 " +
                "for Draft or Discarded versions. includeDeleted=true is administrator-only.")
            .Produces<PagedResult<DatasetValidationRunSummaryDto>>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound);

        validation.MapGet("/validation-runs/{runId:guid}", async (
                Guid projectId,
                Guid datasetId,
                int versionNumber,
                Guid runId,
                bool? includeDeleted,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var run = await sender.SendAsync(
                    new GetDatasetValidationRunQuery(
                        projectId,
                        datasetId,
                        versionNumber,
                        runId,
                        includeDeleted ?? false),
                    cancellationToken);

                return Results.Ok(run);
            })
            .RequireAuthorization()
            .WithName("GetDatasetValidationRun")
            .WithSummary("Returns one validation run with its stored issue list.")
            .WithDescription(
                "Administrators and project members can read one validation report. Viewers receive " +
                "403 for reports of Draft or Discarded versions. includeDeleted=true is " +
                "administrator-only.")
            .Produces<DatasetValidationRunDto>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound);

        return group;
    }
}

/// <summary>Body of <c>POST /api/v1/projects/{projectId}/datasets/{datasetId}/versions</c>.</summary>
public sealed record CreateDatasetVersionRequest(
    string? Description,
    string? Source,
    string? License,
    string? SourceUrl,
    string? Citation);

/// <summary>Body of <c>PUT /api/v1/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}</c>.</summary>
public sealed record UpdateDatasetVersionRequest(
    string? Description,
    string? Source,
    string? License,
    string? SourceUrl,
    string? Citation);
