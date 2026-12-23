namespace ZabanLab.Application.Common.Exceptions;

/// <summary>
/// Raised when the request cannot be authenticated, for example a wrong password or an
/// expired refresh token. The API returns HTTP 401 with a generic message.
/// </summary>
public sealed class UnauthorizedException : Exception
{
    public UnauthorizedException(string message = "Authentication is required.")
        : base(message)
    {
    }
}
