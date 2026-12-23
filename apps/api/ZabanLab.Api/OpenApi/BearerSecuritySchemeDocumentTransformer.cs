using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace ZabanLab.Api.OpenApi;

/// <summary>
/// Adds the bearer security scheme to the OpenAPI document, so viewers show an
/// "Authorize" button and clients know how to send the access token.
/// </summary>
public sealed class BearerSecuritySchemeDocumentTransformer : IOpenApiDocumentTransformer
{
    public Task TransformAsync(
        OpenApiDocument document,
        OpenApiDocumentTransformerContext context,
        CancellationToken cancellationToken)
    {
        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();

        document.Components.SecuritySchemes["Bearer"] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            Description =
                "JWT access token from POST /api/v1/auth/login. " +
                "Send it as: Authorization: Bearer <accessToken>."
        };

        return Task.CompletedTask;
    }
}
