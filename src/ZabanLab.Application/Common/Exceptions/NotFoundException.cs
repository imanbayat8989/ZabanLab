namespace ZabanLab.Application.Common.Exceptions;

/// <summary>
/// Raised when a requested resource does not exist. The API returns HTTP 404.
/// </summary>
public sealed class NotFoundException : Exception
{
    public NotFoundException(string message)
        : base(message)
    {
    }

    public NotFoundException(string resource, object key)
        : base($"{resource} with identifier '{key}' was not found.")
    {
    }
}
