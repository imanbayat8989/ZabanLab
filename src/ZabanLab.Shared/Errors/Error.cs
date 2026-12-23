namespace ZabanLab.Shared.Errors;

/// <summary>
/// A domain or application error that is safe to expose to API clients.
/// </summary>
public sealed record Error(string Code, string Message, ErrorType Type = ErrorType.Unexpected)
{
    public IReadOnlyDictionary<string, string[]> Details { get; init; } =
        new Dictionary<string, string[]>(StringComparer.Ordinal);

    public static Error None { get; } = new(string.Empty, string.Empty, ErrorType.None);

    public static Error Validation(string message, string code = ErrorCodes.Validation) =>
        new(code, message, ErrorType.Validation);

    public static Error NotFound(string message, string code = ErrorCodes.NotFound) =>
        new(code, message, ErrorType.NotFound);

    public static Error Conflict(string message, string code = ErrorCodes.Conflict) =>
        new(code, message, ErrorType.Conflict);

    public static Error Unauthorized(string message, string code = ErrorCodes.Unauthorized) =>
        new(code, message, ErrorType.Unauthorized);

    public static Error Forbidden(string message, string code = ErrorCodes.Forbidden) =>
        new(code, message, ErrorType.Forbidden);

    public static Error Unavailable(string message, string code = ErrorCodes.Unavailable) =>
        new(code, message, ErrorType.Unavailable);

    public static Error Unexpected(string message, string code = ErrorCodes.Unexpected) =>
        new(code, message, ErrorType.Unexpected);

    public Error WithDetails(IReadOnlyDictionary<string, string[]> details) => this with { Details = details };
}
