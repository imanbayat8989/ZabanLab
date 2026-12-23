using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using ZabanLab.Shared.Contracts;
using ZabanLab.Shared.Errors;

namespace ZabanLab.Infrastructure.Authentication;

/// <summary>
/// Writes the same JSON error contract for authentication and authorization failures that
/// the exception middleware uses, so clients always parse one shape.
/// </summary>
internal static class JwtBearerErrorResponses
{
    public static async Task WriteUnauthorizedAsync(JwtBearerChallengeContext context)
    {
        context.HandleResponse();

        await WriteAsync(
            context.HttpContext,
            StatusCodes.Status401Unauthorized,
            ErrorCodes.Unauthorized,
            "Authentication is required.",
            ErrorType.Unauthorized);
    }

    public static async Task WriteForbiddenAsync(ForbiddenContext context) =>
        await WriteAsync(
            context.HttpContext,
            StatusCodes.Status403Forbidden,
            ErrorCodes.Forbidden,
            "You are not allowed to do this.",
            ErrorType.Forbidden);

    private static async Task WriteAsync(
        HttpContext httpContext,
        int statusCode,
        string code,
        string message,
        ErrorType type)
    {
        if (httpContext.Response.HasStarted)
        {
            return;
        }

        httpContext.Response.Clear();
        httpContext.Response.StatusCode = statusCode;
        httpContext.Response.ContentType = "application/json";

        var details = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["traceId"] = [System.Diagnostics.Activity.Current?.TraceId.ToString() ?? httpContext.TraceIdentifier]
        };

        var payload = ApiResponse.Fail(new ApiError(code, message, type.ToString(), details));

        await httpContext.Response.WriteAsJsonAsync(payload);
    }
}
