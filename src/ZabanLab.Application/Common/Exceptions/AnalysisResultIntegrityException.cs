namespace ZabanLab.Application.Common.Exceptions;

/// <summary>
/// Raised by the worker persistence path when persisted result rows do not match the
/// immutable input snapshot or cannot satisfy the completion invariants.
/// It never escapes to an HTTP response.
/// </summary>
public sealed class AnalysisResultIntegrityException : Exception
{
    public AnalysisResultIntegrityException(string message)
        : base(message)
    {
    }
}
