namespace ZabanLab.Application.Common.Exceptions;

/// <summary>
/// Raised when a dependency outside this service fails. The API returns HTTP 502.
/// </summary>
public sealed class ExternalServiceException : Exception
{
    public ExternalServiceException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
