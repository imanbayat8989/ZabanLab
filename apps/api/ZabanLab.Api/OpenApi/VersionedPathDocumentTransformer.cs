using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace ZabanLab.Api.OpenApi;

/// <summary>
/// Replaces the route version placeholder with the current API version, so viewers show
/// real paths such as /api/v1/auth/login and do not ask for a version parameter.
/// </summary>
public sealed class VersionedPathDocumentTransformer : IOpenApiDocumentTransformer
{
    public Task TransformAsync(
        OpenApiDocument document,
        OpenApiDocumentTransformerContext context,
        CancellationToken cancellationToken)
    {
        foreach (var path in document.Paths)
        {
            if (path.Value.Operations is null)
            {
                continue;
            }

            foreach (var operation in path.Value.Operations.Values)
            {
                if (operation.Parameters is null)
                {
                    continue;
                }

                for (var index = operation.Parameters.Count - 1; index >= 0; index--)
                {
                    var parameter = operation.Parameters[index];
                    if (parameter.Name == "version" && parameter.In == ParameterLocation.Path)
                    {
                        operation.Parameters.RemoveAt(index);
                    }
                }
            }
        }

        document.Paths = ApiDocumentPaths.Normalize(document.Paths, "v{version}", "v1");

        return Task.CompletedTask;
    }
}
