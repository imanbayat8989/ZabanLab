namespace ZabanLab.Application.Common.Exceptions;

/// <summary>
/// Raised when a request fails FluentValidation. The API returns HTTP 400 with field errors.
/// </summary>
public sealed class RequestValidationException : Exception
{
    public RequestValidationException(IReadOnlyDictionary<string, string[]> errors)
        : base("One or more validation errors occurred.")
    {
        Errors = errors;
    }

    public IReadOnlyDictionary<string, string[]> Errors { get; }
}
