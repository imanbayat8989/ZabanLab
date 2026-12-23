using System.Diagnostics;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Domain.Common;
using ZabanLab.Shared.Contracts;
using ZabanLab.Shared.Errors;

namespace ZabanLab.Api.Middleware;

/// <summary>
/// Converts every unhandled exception into the same JSON error contract.
/// Internal details are logged, never returned to clients.
/// </summary>
public sealed class ExceptionHandlingMiddleware
{
    private static readonly IReadOnlyDictionary<string, string[]> NoDetails =
        new Dictionary<string, string[]>(StringComparer.Ordinal);

    private readonly RequestDelegate _next;
    private readonly ILogger<ExceptionHandlingMiddleware> _logger;

    public ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context, IHostEnvironment environment)
    {
        try
        {
            await _next(context);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            _logger.LogDebug("Request {Method} {Path} was cancelled by the client.",
                context.Request.Method, context.Request.Path);
        }
        catch (Exception exception)
        {
            await WriteErrorAsync(context, exception, environment);
        }
    }

    private async Task WriteErrorAsync(HttpContext context, Exception exception, IHostEnvironment environment)
    {
        var (statusCode, code, message, details) = exception switch
        {
            RequestValidationException validation => (
                StatusCodes.Status400BadRequest,
                ErrorCodes.Validation,
                "One or more validation errors occurred.",
                validation.Errors),
            DomainValidationException domainValidation => (
                StatusCodes.Status400BadRequest,
                ErrorCodes.Validation,
                domainValidation.Message,
                NoDetails),
            UnauthorizedException unauthorized => (
                StatusCodes.Status401Unauthorized,
                ErrorCodes.Unauthorized,
                unauthorized.Message,
                NoDetails),
            ForbiddenException forbidden => (
                StatusCodes.Status403Forbidden,
                ErrorCodes.Forbidden,
                forbidden.Message,
                NoDetails),
            NotFoundException notFound => (
                StatusCodes.Status404NotFound,
                ErrorCodes.NotFound,
                notFound.Message,
                NoDetails),
            ConflictException conflict => (
                StatusCodes.Status409Conflict,
                ErrorCodes.Conflict,
                conflict.Message,
                NoDetails),
            DomainException domain => (
                StatusCodes.Status409Conflict,
                domain.Code,
                domain.Message,
                NoDetails),
            UnauthorizedAccessException => (
                StatusCodes.Status401Unauthorized,
                ErrorCodes.Unauthorized,
                "Authentication is required.",
                NoDetails),
            ExternalServiceException external => (
                StatusCodes.Status502BadGateway,
                ErrorCodes.ExternalServiceFailure,
                external.Message,
                NoDetails),
            _ => (
                StatusCodes.Status500InternalServerError,
                ErrorCodes.Unexpected,
                "An unexpected error occurred.",
                NoDetails)
        };

        if (statusCode >= StatusCodes.Status500InternalServerError)
        {
            _logger.LogError(exception, "Unhandled exception for {Method} {Path}.",
                context.Request.Method, context.Request.Path);
        }
        else
        {
            _logger.LogWarning("Request {Method} {Path} failed with {StatusCode}: {Message}",
                context.Request.Method, context.Request.Path, statusCode, message);
        }

        if (context.Response.HasStarted)
        {
            _logger.LogWarning("The response already started; the error body was not written.");
            return;
        }

        context.Response.Clear();
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/json";

        var errorDetails = new Dictionary<string, string[]>(details, StringComparer.Ordinal);
        errorDetails["traceId"] = [Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier];

        if (environment.IsDevelopment() && statusCode >= StatusCodes.Status500InternalServerError)
        {
            errorDetails["exception"] = [exception.GetType().Name];
        }

        var payload = ApiResponse.Fail(new ApiError(code, message, MapErrorType(code).ToString(), errorDetails));

        await context.Response.WriteAsJsonAsync(payload);
    }

    private static ErrorType MapErrorType(string code) => code switch
    {
        ErrorCodes.Validation => ErrorType.Validation,
        ErrorCodes.NotFound => ErrorType.NotFound,
        ErrorCodes.Conflict => ErrorType.Conflict,
        ErrorCodes.Unauthorized => ErrorType.Unauthorized,
        ErrorCodes.Forbidden => ErrorType.Forbidden,
        ErrorCodes.ExternalServiceFailure => ErrorType.Unavailable,
        ErrorCodes.DomainRuleViolated => ErrorType.Conflict,
        _ => ErrorType.Unexpected
    };
}
