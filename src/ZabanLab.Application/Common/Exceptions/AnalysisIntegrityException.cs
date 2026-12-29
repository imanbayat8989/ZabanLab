namespace ZabanLab.Application.Common.Exceptions;

/// <summary>
/// Raised by the worker persistence path when a stored document result does not match
/// the immutable published document snapshot. It never escapes to an HTTP response.
/// </summary>
public sealed class AnalysisIntegrityException : Exception
{
    public AnalysisIntegrityException(string message)
        : base(message)
    {
    }
}
