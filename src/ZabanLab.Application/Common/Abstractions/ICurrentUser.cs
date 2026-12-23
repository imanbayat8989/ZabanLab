namespace ZabanLab.Application.Common.Abstractions;

/// <summary>
/// The authenticated caller of the current request. Implemented on top of HttpContext.
/// </summary>
public interface ICurrentUser
{
    Guid? UserId { get; }

    string? UserName { get; }

    string? Email { get; }

    bool IsAuthenticated { get; }

    /// <summary>
    /// Client address of the current request, recorded with refresh tokens.
    /// </summary>
    string? IpAddress { get; }

    bool IsInRole(string role);
}
