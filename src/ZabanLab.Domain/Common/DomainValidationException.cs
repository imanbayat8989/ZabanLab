namespace ZabanLab.Domain.Common;

/// <summary>
/// Raised when input breaks a domain rule, for example a too long project name.
/// </summary>
public sealed class DomainValidationException : DomainException
{
    public DomainValidationException(string message)
        : base(message, DomainErrorCodes.Validation)
    {
    }
}
