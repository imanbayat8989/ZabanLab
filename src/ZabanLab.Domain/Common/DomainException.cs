namespace ZabanLab.Domain.Common;

/// <summary>
/// Raised when a domain invariant is broken. It carries a stable error code.
/// </summary>
public class DomainException : Exception
{
    public DomainException(string message, string code = DomainErrorCodes.RuleViolated)
        : base(message)
    {
        Code = code;
    }

    public DomainException(string message, Exception innerException, string code = DomainErrorCodes.RuleViolated)
        : base(message, innerException)
    {
        Code = code;
    }

    public string Code { get; }
}
