using Microsoft.OpenApi;

namespace ZabanLab.Api.OpenApi;

/// <summary>
/// Shared path rewriting for the built-in OpenAPI document and the Swashbuckle document.
/// </summary>
internal static class ApiDocumentPaths
{
    public static OpenApiPaths Normalize(OpenApiPaths paths, string placeholder, string replacement)
    {
        var normalized = new OpenApiPaths();

        foreach (var path in paths)
        {
            normalized[path.Key.Replace(placeholder, replacement, StringComparison.Ordinal)] = path.Value;
        }

        return normalized;
    }
}
