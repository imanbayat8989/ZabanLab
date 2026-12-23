using ZabanLab.Shared.Errors;

namespace ZabanLab.Shared.Contracts;

/// <summary>
/// Envelope used by endpoints that return a payload.
/// </summary>
public sealed record ApiResponse<T>(bool Success, T? Data, ApiError? Error)
{
    public static ApiResponse<T> Ok(T data) => new(true, data, null);

    public static ApiResponse<T> Fail(ApiError error) => new(false, default, error);
}

/// <summary>
/// Envelope used by error responses. It has the same shape as <see cref="ApiResponse{T}"/>.
/// </summary>
public sealed record ApiResponse(bool Success, ApiError? Error)
{
    public static ApiResponse Fail(ApiError error) => new(false, error);
}

/// <summary>
/// Public, stable error contract returned to API clients.
/// </summary>
public sealed record ApiError(
    string Code,
    string Message,
    string Type,
    IReadOnlyDictionary<string, string[]>? Details = null)
{
    public static ApiError From(Error error) =>
        new(error.Code, error.Message, error.Type.ToString(), error.Details.Count == 0 ? null : error.Details);
}
