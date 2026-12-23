namespace ZabanLab.Application.Common.Exceptions;

/// <summary>
/// Raised when a request conflicts with the current state. The API returns HTTP 409.
/// </summary>
public sealed class ConflictException : Exception
{
    public ConflictException(string message)
        : base(message)
    {
    }
}
