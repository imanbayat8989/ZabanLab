namespace ZabanLab.Application.Common.Exceptions;

/// <summary>
/// Raised when an authenticated caller is not allowed to do something. The API returns HTTP 403.
/// </summary>
public sealed class ForbiddenException : Exception
{
    public ForbiddenException(string message = "You are not allowed to do this.")
        : base(message)
    {
    }
}
