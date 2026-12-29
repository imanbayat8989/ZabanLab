using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.Datasets.Documents.AddDatasetDocuments;
using ZabanLab.Application.Modules.Datasets.Documents.DeleteDatasetDocument;
using ZabanLab.Application.Modules.Datasets.Documents.GetDatasetDocument;
using ZabanLab.Application.Modules.Datasets.Documents.ListDatasetDocuments;
using ZabanLab.Application.Modules.Datasets.Documents.UpdateDatasetDocument;
using ZabanLab.Shared.Contracts;

namespace ZabanLab.Api.Endpoints;

/// <summary>
/// Draft document batch, read, update and delete routes.
/// </summary>
public static class DatasetDocumentEndpoints
{
    public static RouteGroupBuilder MapDatasetDocumentEndpoints(this RouteGroupBuilder group)
    {
        var documents = group
            .MapGroup("/projects/{projectId:guid}/datasets/{datasetId:guid}/versions/{versionNumber:int}/documents")
            .WithTags("Dataset Documents");

        documents.MapGet("/", async (
                Guid projectId,
                Guid datasetId,
                int versionNumber,
                int? page,
                int? pageSize,
                string? search,
                bool? includeDeleted,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var result = await sender.SendAsync(
                    new ListDatasetDocumentsQuery(
                        projectId,
                        datasetId,
                        versionNumber,
                        page ?? 1,
                        pageSize ?? 20,
                        search,
                        includeDeleted ?? false),
                    cancellationToken);

                return Results.Ok(result);
            })
            .RequireAuthorization()
            .WithName("ListDatasetDocuments")
            .WithSummary("Lists document summaries of one dataset version.")
            .WithDescription(
                "Administrators and project members can list document summaries. Viewers receive 403 " +
                "for Draft or Discarded versions. Search matches external ID, title or text. " +
                "includeDeleted=true is administrator-only.")
            .Produces<PagedResult<DatasetDocumentSummaryDto>>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound);

        documents.MapPost("/", async (
                Guid projectId,
                Guid datasetId,
                int versionNumber,
                AddDatasetDocumentsRequest request,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var inputs = request.Documents?
                    .Select(document => new DatasetDocumentInput(
                        document.ExternalId,
                        document.Title,
                        document.Text))
                    .ToArray() ?? [];

                var result = await sender.SendAsync(
                    new AddDatasetDocumentsCommand(projectId, datasetId, versionNumber, inputs),
                    cancellationToken);

                return Results.Created(
                    $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/documents",
                    result);
            })
            .RequireAuthorization()
            .WithName("AddDatasetDocuments")
            .WithSummary("Adds a JSON batch of documents to a Draft version.")
            .WithDescription(
                "Administrators, project Owners and project Collaborators can add 1 to 500 documents " +
                "to a Draft version while the project is writable. The whole batch commits atomically " +
                "and increments ContentRevision once. Text is stored exactly as supplied in Persian " +
                "and other Unicode text; no normalization or parsing is applied.")
            .Produces<DatasetDocumentBatchResultDto>(StatusCodes.Status201Created)
            .Produces<ApiResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiResponse>(StatusCodes.Status409Conflict);

        documents.MapGet("/{documentId:guid}", async (
                Guid projectId,
                Guid datasetId,
                int versionNumber,
                Guid documentId,
                bool? includeDeleted,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var document = await sender.SendAsync(
                    new GetDatasetDocumentQuery(
                        projectId,
                        datasetId,
                        versionNumber,
                        documentId,
                        includeDeleted ?? false),
                    cancellationToken);

                return Results.Ok(document);
            })
            .RequireAuthorization()
            .WithName("GetDatasetDocument")
            .WithSummary("Returns one document including its full text.")
            .WithDescription(
                "Administrators and project members can read a document. Viewers receive 403 for " +
                "Draft or Discarded version documents. The parent project, dataset and version must " +
                "match. includeDeleted=true is administrator-only.")
            .Produces<DatasetDocumentDto>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound);

        documents.MapPut("/{documentId:guid}", async (
                Guid projectId,
                Guid datasetId,
                int versionNumber,
                Guid documentId,
                UpdateDatasetDocumentRequest request,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var document = await sender.SendAsync(
                    new UpdateDatasetDocumentCommand(
                        projectId,
                        datasetId,
                        versionNumber,
                        documentId,
                        request.ExternalId,
                        request.Title,
                        request.Text),
                    cancellationToken);

                return Results.Ok(document);
            })
            .RequireAuthorization()
            .WithName("UpdateDatasetDocument")
            .WithSummary("Replaces a Draft document and increments ContentRevision once.")
            .WithDescription(
                "Administrators, project Owners and project Collaborators can update a Draft document " +
                "while the project is writable. The request replaces externalId, title and text, " +
                "recomputes CharacterCount and the lower-case SHA-256 TextHash, and increments " +
                "ContentRevision exactly once on every successful update, even when the submitted " +
                "values are identical. Published and Discarded versions return 409.")
            .Produces<DatasetDocumentDto>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiResponse>(StatusCodes.Status409Conflict);

        documents.MapDelete("/{documentId:guid}", async (
                Guid projectId,
                Guid datasetId,
                int versionNumber,
                Guid documentId,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                await sender.SendAsync(
                    new DeleteDatasetDocumentCommand(projectId, datasetId, versionNumber, documentId),
                    cancellationToken);

                return Results.NoContent();
            })
            .RequireAuthorization()
            .WithName("DeleteDatasetDocument")
            .WithSummary("Removes a document from a Draft version.")
            .WithDescription(
                "Administrators, project Owners and project Collaborators can remove a document from " +
                "a Draft version while the project is writable. The operation hard-deletes the Draft " +
                "row, increments ContentRevision once and records an activity entry.")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiResponse>(StatusCodes.Status409Conflict);

        return group;
    }
}

/// <summary>Body of <c>POST /api/v1/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/documents</c>.</summary>
public sealed record AddDatasetDocumentsRequest(IReadOnlyList<DatasetDocumentRequest>? Documents);

/// <summary>One document inside a batch request.</summary>
public sealed record DatasetDocumentRequest(
    string? ExternalId,
    string? Title,
    string Text);

/// <summary>Body of <c>PUT /api/v1/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/documents/{documentId}</c>.</summary>
public sealed record UpdateDatasetDocumentRequest(
    string? ExternalId,
    string? Title,
    string Text);
