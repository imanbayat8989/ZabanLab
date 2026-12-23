using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace ZabanLab.Api.OpenApi;

/// <summary>
/// Swashbuckle counterpart of <see cref="VersionedPathDocumentTransformer"/>. Replaces the
/// route version placeholder with the current API version, so Swagger UI shows real paths
/// such as /api/v1/auth/login and does not ask for a version parameter.
/// </summary>
public sealed class VersionedPathDocumentFilter : IDocumentFilter
{
    public void Apply(OpenApiDocument swaggerDoc, DocumentFilterContext context)
    {
        foreach (var path in swaggerDoc.Paths)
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

        swaggerDoc.Paths = ApiDocumentPaths.Normalize(swaggerDoc.Paths, "v{version}", "v1");
    }
}
