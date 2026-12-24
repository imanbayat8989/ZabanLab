using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.Datasets.Activity.GetDatasetActivity;
using ZabanLab.Application.Modules.Datasets.Audit.ListDeletedDatasets;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.Datasets.Datasets.ArchiveDataset;
using ZabanLab.Application.Modules.Datasets.Datasets.CreateDataset;
using ZabanLab.Application.Modules.Datasets.Datasets.DeleteDataset;
using ZabanLab.Application.Modules.Datasets.Datasets.DeprecateDataset;
using ZabanLab.Application.Modules.Datasets.Datasets.GetDataset;
using ZabanLab.Application.Modules.Datasets.Datasets.ListDatasets;
using ZabanLab.Application.Modules.Datasets.Datasets.UpdateDataset;
using ZabanLab.Infrastructure;
using ZabanLab.Shared.Contracts;

namespace ZabanLab.Api.Endpoints;

/// <summary>
/// Dataset CRUD, lifecycle transitions, activity and administrator audit routes.
/// Handlers enforce project membership, role and resource-state rules.
/// </summary>
public static class DatasetEndpoints
{
    public static RouteGroupBuilder MapDatasetEndpoints(this RouteGroupBuilder group)
    {
        var datasets = group
            .MapGroup("/projects/{projectId:guid}/datasets")
            .WithTags("Datasets");

        datasets.MapPost("/", async (
                Guid projectId,
                CreateDatasetRequest request,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var dataset = await sender.SendAsync(
                    new CreateDatasetCommand(
                        projectId,
                        request.Name,
                        request.Description,
                        request.LanguageCode),
                    cancellationToken);

                return Results.Created(
                    $"/api/v1/projects/{projectId}/datasets/{dataset.Id}",
                    dataset);
            })
            .RequireAuthorization()
            .WithName("CreateDataset")
            .WithSummary("Creates a dataset and its initial Draft version.")
            .WithDescription(
                "Administrators, project Owners and project Collaborators can create a dataset while " +
                "the project is writable. The dataset starts in Draft status with version 1 in Draft " +
                "status and ContentRevision 1. Dataset names are unique per project while live.")
            .Produces<DatasetDto>(StatusCodes.Status201Created)
            .Produces<ApiResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiResponse>(StatusCodes.Status409Conflict);

        datasets.MapGet("/", async (
                Guid projectId,
                int? page,
                int? pageSize,
                string? status,
                string? search,
                string? sortBy,
                string? sortDirection,
                bool? includeDeleted,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var result = await sender.SendAsync(
                    new ListDatasetsQuery(
                        projectId,
                        page ?? 1,
                        pageSize ?? 20,
                        status,
                        search,
                        sortBy ?? "createdAtUtc",
                        sortDirection ?? "desc",
                        includeDeleted ?? false),
                    cancellationToken);

                return Results.Ok(result);
            })
            .RequireAuthorization()
            .WithName("ListDatasets")
            .WithSummary("Lists live datasets of one project with filters and pagination.")
            .WithDescription(
                "Administrators and project members can list datasets. Global Reviewers without " +
                "project membership receive 403. Soft-deleted datasets are hidden on normal routes. " +
                "includeDeleted=true is administrator-only. Filter with status or search text and " +
                "sort by name, status, createdAtUtc, updatedAtUtc or latestVersionNumber.")
            .Produces<PagedResult<DatasetDto>>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound);

        datasets.MapGet("/{datasetId:guid}", async (
                Guid projectId,
                Guid datasetId,
                bool? includeDeleted,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var dataset = await sender.SendAsync(
                    new GetDatasetQuery(projectId, datasetId, includeDeleted ?? false),
                    cancellationToken);

                return Results.Ok(dataset);
            })
            .RequireAuthorization()
            .WithName("GetDataset")
            .WithSummary("Returns one dataset.")
            .WithDescription(
                "Administrators and project members can read live dataset metadata. A soft-deleted " +
                "dataset returns 404 on the normal route. includeDeleted=true is administrator-only " +
                "and loads soft-deleted datasets and datasets hidden by a soft-deleted project.")
            .Produces<DatasetDto>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound);

        datasets.MapPut("/{datasetId:guid}", async (
                Guid projectId,
                Guid datasetId,
                UpdateDatasetRequest request,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var dataset = await sender.SendAsync(
                    new UpdateDatasetCommand(
                        projectId,
                        datasetId,
                        request.Name,
                        request.Description,
                        request.LanguageCode),
                    cancellationToken);

                return Results.Ok(dataset);
            })
            .RequireAuthorization()
            .WithName("UpdateDataset")
            .WithSummary("Replaces dataset metadata.")
            .WithDescription(
                "Administrators, project Owners and project Collaborators can update a live Draft or " +
                "Active dataset while the project is writable. Dataset metadata changes do not change " +
                "ContentRevision. The dataset name must stay unique among live datasets in the project.")
            .Produces<DatasetDto>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiResponse>(StatusCodes.Status409Conflict);

        datasets.MapDelete("/{datasetId:guid}", async (
                Guid projectId,
                Guid datasetId,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                await sender.SendAsync(new DeleteDatasetCommand(projectId, datasetId), cancellationToken);
                return Results.NoContent();
            })
            .RequireAuthorization()
            .WithName("DeleteDataset")
            .WithSummary("Soft-deletes a dataset.")
            .WithDescription(
                "Only project Owners and Administrators can soft-delete a live dataset while the " +
                "project is writable. Dataset rows, versions, documents, assets and activity are " +
                "retained for audit. Normal reads return 404 afterwards; administrators can use " +
                "includeDeleted=true or GET /api/v1/datasets/deleted.")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiResponse>(StatusCodes.Status409Conflict);

        datasets.MapPost("/{datasetId:guid}/deprecate", async (
                Guid projectId,
                Guid datasetId,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var dataset = await sender.SendAsync(
                    new DeprecateDatasetCommand(projectId, datasetId),
                    cancellationToken);

                return Results.Ok(dataset);
            })
            .RequireAuthorization()
            .WithName("DeprecateDataset")
            .WithSummary("Moves an Active dataset to Deprecated.")
            .WithDescription(
                "Only project Owners and Administrators can deprecate an Active dataset while the " +
                "project is writable. The dataset must not have a Draft version.")
            .Produces<DatasetDto>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiResponse>(StatusCodes.Status409Conflict);

        datasets.MapPost("/{datasetId:guid}/archive", async (
                Guid projectId,
                Guid datasetId,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var dataset = await sender.SendAsync(
                    new ArchiveDatasetCommand(projectId, datasetId),
                    cancellationToken);

                return Results.Ok(dataset);
            })
            .RequireAuthorization()
            .WithName("ArchiveDataset")
            .WithSummary("Archives a dataset.")
            .WithDescription(
                "Only project Owners and Administrators can archive a Dataset in Draft, Active or " +
                "Deprecated status while the project is writable. A Draft version is discarded in " +
                "the same transaction. Archived is terminal.")
            .Produces<DatasetDto>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiResponse>(StatusCodes.Status409Conflict);

        datasets.MapGet("/{datasetId:guid}/activity", async (
                Guid projectId,
                Guid datasetId,
                int? page,
                int? pageSize,
                bool? includeDeleted,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var result = await sender.SendAsync(
                    new GetDatasetActivityQuery(
                        projectId,
                        datasetId,
                        page ?? 1,
                        pageSize ?? 20,
                        includeDeleted ?? false),
                    cancellationToken);

                return Results.Ok(result);
            })
            .RequireAuthorization()
            .WithTags("Dataset Activity")
            .WithName("GetDatasetActivity")
            .WithSummary("Lists the append-only audit history of one dataset.")
            .WithDescription(
                "Administrators and project members can read dataset activity. Global non-members " +
                "receive 403. includeDeleted=true is administrator-only. Activity summaries never " +
                "contain document text, file bytes or storage keys.")
            .Produces<PagedResult<DatasetActivityDto>>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound);

        var audit = group.MapGroup("/datasets").WithTags("Dataset Audit");

        audit.MapGet("/deleted", async (
                int? page,
                int? pageSize,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var result = await sender.SendAsync(
                    new ListDeletedDatasetsQuery(page ?? 1, pageSize ?? 20),
                    cancellationToken);

                return Results.Ok(result);
            })
            .RequireAuthorization(AuthorizationPolicies.AdministratorOnly)
            .WithName("ListDeletedDatasets")
            .WithSummary("Lists soft-deleted datasets for administrator audit.")
            .WithDescription(
                "Administrators only. Returns only datasets whose own soft-delete flag is set. " +
                "Datasets hidden only because their parent project is soft-deleted are not listed; " +
                "administrators can read those through nested audit routes with includeDeleted=true.")
            .Produces<PagedResult<DeletedDatasetDto>>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden);

        return group;
    }
}

/// <summary>Body of <c>POST /api/v1/projects/{projectId}/datasets</c>.</summary>
public sealed record CreateDatasetRequest(
    string Name,
    string? Description,
    string? LanguageCode);

/// <summary>Body of <c>PUT /api/v1/projects/{projectId}/datasets/{datasetId}</c>.</summary>
public sealed record UpdateDatasetRequest(
    string Name,
    string? Description,
    string? LanguageCode);
