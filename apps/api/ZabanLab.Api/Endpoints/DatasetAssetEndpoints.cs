using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.Datasets.Assets.DeleteDatasetAsset;
using ZabanLab.Application.Modules.Datasets.Assets.DownloadDatasetAsset;
using ZabanLab.Application.Modules.Datasets.Assets.GetDatasetAsset;
using ZabanLab.Application.Modules.Datasets.Assets.ListDatasetAssets;
using ZabanLab.Application.Modules.Datasets.Assets.UploadDatasetAsset;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Domain.Modules.Datasets;
using ZabanLab.Shared.Contracts;
using ZabanLab.Shared.Errors;

namespace ZabanLab.Api.Endpoints;

/// <summary>
/// Draft asset upload, metadata, deletion and authorized streaming download routes.
/// </summary>
public static class DatasetAssetEndpoints
{
    public static RouteGroupBuilder MapDatasetAssetEndpoints(this RouteGroupBuilder group)
    {
        var assets = group
            .MapGroup("/projects/{projectId:guid}/datasets/{datasetId:guid}/versions/{versionNumber:int}/assets")
            .WithTags("Dataset Assets");

        assets.MapGet("/", async (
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
                    new ListDatasetAssetsQuery(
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
            .WithName("ListDatasetAssets")
            .WithSummary("Lists asset metadata of one dataset version.")
            .WithDescription(
                "Administrators and project members can list asset metadata. Viewers receive 403 for " +
                "Draft or Discarded versions. Storage keys and physical paths are never returned. " +
                "includeDeleted=true is administrator-only.")
            .Produces<PagedResult<DatasetAssetDto>>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound);

        assets.MapPost("/", async (
                Guid projectId,
                Guid datasetId,
                int versionNumber,
                HttpRequest request,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                if (!request.HasFormContentType)
                {
                    throw Validation("File", "A multipart/form-data upload with one file is required.");
                }

                IFormCollection form;

                try
                {
                    form = await request.ReadFormAsync(cancellationToken);
                }
                catch (InvalidDataException)
                {
                    return Results.Json(
                        ApiResponse.Fail(new ApiError(
                            ErrorCodes.Validation,
                            "The multipart request is too large or malformed.",
                            ErrorType.Validation.ToString(),
                            new Dictionary<string, string[]>
                            {
                                ["File"] = ["The multipart request is too large or malformed."]
                            })),
                        statusCode: StatusCodes.Status413PayloadTooLarge);
                }

                if (form.Files.Count != 1)
                {
                    throw Validation("File", "Exactly one file part is required.");
                }

                var assetTypeValue = form["assetType"].ToString();

                if (!Enum.TryParse<DatasetAssetType>(assetTypeValue, ignoreCase: true, out var assetType) ||
                    !Enum.IsDefined(assetType))
                {
                    throw Validation(
                        "AssetType",
                        $"The asset type must be one of: {string.Join(", ", Enum.GetNames<DatasetAssetType>())}.");
                }

                var file = form.Files[0];

                await using var uploadedStream = file.OpenReadStream();
                Stream content = uploadedStream;
                string? temporaryPath = null;

                try
                {
                    if (!content.CanSeek)
                    {
                        temporaryPath = Path.Combine(
                            Path.GetTempPath(),
                            $"zabanlab-upload-{Guid.NewGuid():N}.tmp");
                        await using (var copy = new FileStream(
                                         temporaryPath,
                                         FileMode.CreateNew,
                                         FileAccess.Write,
                                         FileShare.None,
                                         bufferSize: 81920,
                                         FileOptions.Asynchronous | FileOptions.SequentialScan))
                        {
                            await content.CopyToAsync(copy, cancellationToken);
                        }

                        content = new FileStream(
                            temporaryPath,
                            FileMode.Open,
                            FileAccess.Read,
                            FileShare.Read,
                            bufferSize: 81920,
                            FileOptions.Asynchronous | FileOptions.SequentialScan);
                    }

                    var asset = await sender.SendAsync(
                        new UploadDatasetAssetCommand(
                            projectId,
                            datasetId,
                            versionNumber,
                            assetType,
                            file.FileName,
                            content),
                        cancellationToken);

                    return Results.Created(
                        $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/assets/{asset.Id}",
                        asset);
                }
                finally
                {
                    if (!ReferenceEquals(content, uploadedStream))
                    {
                        await content.DisposeAsync();
                    }

                    if (temporaryPath is not null)
                    {
                        try
                        {
                            File.Delete(temporaryPath);
                        }
                        catch (IOException)
                        {
                        }
                        catch (UnauthorizedAccessException)
                        {
                        }
                    }
                }
            })
            .RequireAuthorization()
            .DisableAntiforgery()
            .WithName("UploadDatasetAsset")
            .WithSummary("Uploads one source asset to a Draft version.")
            .WithDescription(
                "Administrators, project Owners and project Collaborators can upload exactly one file " +
                "as multipart/form-data with fields assetType and file while the project is writable " +
                "and the version is Draft. The server validates the extension, content and UTF-8 " +
                "strictly, ignores the client-supplied content type, streams the bytes to secure local " +
                "storage, computes SHA-256, and creates only asset metadata. It never parses the file " +
                "into documents.")
            .Accepts<UploadDatasetAssetRequest>("multipart/form-data")
            .Produces<DatasetAssetDto>(StatusCodes.Status201Created)
            .Produces<ApiResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiResponse>(StatusCodes.Status409Conflict)
            .Produces(StatusCodes.Status413PayloadTooLarge);

        assets.MapGet("/{assetId:guid}", async (
                Guid projectId,
                Guid datasetId,
                int versionNumber,
                Guid assetId,
                bool? includeDeleted,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var asset = await sender.SendAsync(
                    new GetDatasetAssetQuery(
                        projectId,
                        datasetId,
                        versionNumber,
                        assetId,
                        includeDeleted ?? false),
                    cancellationToken);

                return Results.Ok(asset);
            })
            .RequireAuthorization()
            .WithName("GetDatasetAsset")
            .WithSummary("Returns metadata for one dataset version asset.")
            .WithDescription(
                "Administrators and project members can read asset metadata. Viewers receive 403 for " +
                "Draft or Discarded versions. The parent project, dataset and version must match. " +
                "Storage keys and physical paths are never returned. includeDeleted=true is " +
                "administrator-only.")
            .Produces<DatasetAssetDto>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound);

        assets.MapGet("/{assetId:guid}/download", async (
                Guid projectId,
                Guid datasetId,
                int versionNumber,
                Guid assetId,
                bool? includeDeleted,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var download = await sender.SendAsync(
                    new DownloadDatasetAssetQuery(
                        projectId,
                        datasetId,
                        versionNumber,
                        assetId,
                        includeDeleted ?? false),
                    cancellationToken);

                return new DatasetAssetDownloadResult(download);
            })
            .RequireAuthorization()
            .WithName("DownloadDatasetAsset")
            .WithSummary("Downloads the original file of one dataset version asset.")
            .WithDescription(
                "Administrators and project members can download asset bytes after authorization. " +
                "Viewers receive 403 for Draft or Discarded versions. The response streams the stored " +
                "file with the stored canonical Content-Type, attachment Content-Disposition, " +
                "X-Content-Type-Options: nosniff and Cache-Control: private, no-store. Storage keys " +
                "and physical paths never appear in the response.")
            .Produces(StatusCodes.Status200OK, contentType: "application/octet-stream")
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound);

        assets.MapDelete("/{assetId:guid}", async (
                Guid projectId,
                Guid datasetId,
                int versionNumber,
                Guid assetId,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                await sender.SendAsync(
                    new DeleteDatasetAssetCommand(projectId, datasetId, versionNumber, assetId),
                    cancellationToken);

                return Results.NoContent();
            })
            .RequireAuthorization()
            .WithName("DeleteDatasetAsset")
            .WithSummary("Removes an asset from a Draft version.")
            .WithDescription(
                "Administrators, project Owners and project Collaborators can remove an asset from a " +
                "Draft version while the project is writable. The metadata row is deleted, " +
                "ContentRevision increments once, activity is recorded, and the stored file is deleted " +
                "only after the database transaction commits.")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiResponse>(StatusCodes.Status409Conflict);

        // Short asset routes without a version segment resolve the owning version first, then
        // delegate all authorization, visibility and state checks to the existing handlers.
        var datasetAssets = group
            .MapGroup("/projects/{projectId:guid}/datasets/{datasetId:guid}/assets")
            .WithTags("Dataset Assets");

        datasetAssets.MapGet("/{assetId:guid}", async (
                Guid projectId,
                Guid datasetId,
                Guid assetId,
                bool? includeDeleted,
                IDatasetAssetRepository assetRepository,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var versionNumber = await ResolveVersionNumberAsync(
                    assetRepository,
                    datasetId,
                    assetId,
                    cancellationToken);

                var asset = await sender.SendAsync(
                    new GetDatasetAssetQuery(
                        projectId,
                        datasetId,
                        versionNumber,
                        assetId,
                        includeDeleted ?? false),
                    cancellationToken);

                return Results.Ok(asset);
            })
            .RequireAuthorization()
            .WithName("GetDatasetAssetByDataset")
            .WithSummary("Returns metadata for one dataset asset without a version segment.")
            .WithDescription(
                "Same authorization and response rules as the versioned asset metadata route. The " +
                "server resolves the owning version inside the parent dataset.")
            .Produces<DatasetAssetDto>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound);

        datasetAssets.MapDelete("/{assetId:guid}", async (
                Guid projectId,
                Guid datasetId,
                Guid assetId,
                IDatasetAssetRepository assetRepository,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var versionNumber = await ResolveVersionNumberAsync(
                    assetRepository,
                    datasetId,
                    assetId,
                    cancellationToken);

                await sender.SendAsync(
                    new DeleteDatasetAssetCommand(projectId, datasetId, versionNumber, assetId),
                    cancellationToken);

                return Results.NoContent();
            })
            .RequireAuthorization()
            .WithName("DeleteDatasetAssetByDataset")
            .WithSummary("Removes a Draft dataset asset without a version segment.")
            .WithDescription(
                "Same authorization, Draft-only state rules and cleanup behavior as the versioned " +
                "asset deletion route. The server resolves the owning version inside the dataset.")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiResponse>(StatusCodes.Status409Conflict);

        datasetAssets.MapGet("/{assetId:guid}/download", async (
                Guid projectId,
                Guid datasetId,
                Guid assetId,
                bool? includeDeleted,
                IDatasetAssetRepository assetRepository,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var versionNumber = await ResolveVersionNumberAsync(
                    assetRepository,
                    datasetId,
                    assetId,
                    cancellationToken);

                var download = await sender.SendAsync(
                    new DownloadDatasetAssetQuery(
                        projectId,
                        datasetId,
                        versionNumber,
                        assetId,
                        includeDeleted ?? false),
                    cancellationToken);

                return new DatasetAssetDownloadResult(download);
            })
            .RequireAuthorization()
            .WithName("DownloadDatasetAssetByDataset")
            .WithSummary("Downloads a dataset asset without a version segment.")
            .WithDescription(
                "Same authorization, streaming and response security headers as the versioned " +
                "download route. The server resolves the owning version inside the dataset.")
            .Produces(StatusCodes.Status200OK, contentType: "application/octet-stream")
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound);

        return group;
    }

    private static async Task<int> ResolveVersionNumberAsync(
        IDatasetAssetRepository assetRepository,
        Guid datasetId,
        Guid assetId,
        CancellationToken cancellationToken)
    {
        var versionNumber = await assetRepository.GetVersionNumberAsync(
            datasetId,
            assetId,
            cancellationToken);

        // A missing asset still goes through the existing handler so authorization errors are
        // evaluated before a 404 can reveal whether an asset exists.
        return versionNumber ?? 1;
    }

    private static RequestValidationException Validation(string field, string message) =>
        new(new Dictionary<string, string[]> { [field] = [message] });

    private sealed class DatasetAssetDownloadResult : IResult
    {
        private readonly DatasetAssetDownload _download;

        public DatasetAssetDownloadResult(DatasetAssetDownload download)
        {
            _download = download;
        }

        public async Task ExecuteAsync(HttpContext httpContext)
        {
            var response = httpContext.Response;
            response.StatusCode = StatusCodes.Status200OK;
            response.ContentType = _download.ContentType;
            response.ContentLength = _download.SizeBytes;
            response.Headers["X-Content-Type-Options"] = "nosniff";
            response.Headers["Cache-Control"] = "private, no-store";

            var disposition = new ContentDispositionHeaderValue("attachment");
            disposition.SetHttpFileName(new StringSegment(_download.FileName));
            response.Headers["Content-Disposition"] = disposition.ToString();

            try
            {
                await _download.Content.CopyToAsync(response.Body, httpContext.RequestAborted);
            }
            finally
            {
                await _download.Content.DisposeAsync();
            }
        }
    }
}

/// <summary>Multipart form documented for upload: fields <c>assetType</c> and <c>file</c>.</summary>
public sealed record UploadDatasetAssetRequest(string AssetType, IFormFile File);
