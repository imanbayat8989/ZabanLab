using ZabanLab.Domain.Common;

namespace ZabanLab.Domain.Modules.Datasets;

/// <summary>
/// Immutable issue row of one validation run. Identifiers are snapshot values, not foreign keys.
/// </summary>
public sealed class DatasetValidationIssue : Entity
{
    public const int CodeMaxLength = 64;
    public const int MessageMaxLength = 500;

    private DatasetValidationIssue()
    {
    }

    private DatasetValidationIssue(
        Guid validationRunId,
        ValidationSeverity severity,
        string code,
        string message,
        Guid? documentId,
        Guid? assetId)
    {
        ValidationRunId = validationRunId;
        Severity = severity;
        Code = code;
        Message = message;
        DocumentId = documentId;
        AssetId = assetId;
    }

    public Guid ValidationRunId { get; private set; }

    public ValidationSeverity Severity { get; private set; }

    public string Code { get; private set; } = string.Empty;

    public string Message { get; private set; } = string.Empty;

    public Guid? DocumentId { get; private set; }

    public Guid? AssetId { get; private set; }

    public static DatasetValidationIssue Create(
        Guid validationRunId,
        ValidationSeverity severity,
        string code,
        string message,
        Guid? documentId = null,
        Guid? assetId = null)
    {
        if (validationRunId == Guid.Empty)
        {
            throw new DomainValidationException("A validation issue must belong to a validation run.");
        }

        if (!Enum.IsDefined(severity))
        {
            throw new DomainValidationException("Unknown validation severity.");
        }

        var normalizedCode = code?.Trim() ?? string.Empty;

        if (normalizedCode.Length == 0)
        {
            throw new DomainValidationException("A validation issue code is required.");
        }

        if (normalizedCode.Length > CodeMaxLength)
        {
            throw new DomainValidationException(
                $"A validation issue code cannot be longer than {CodeMaxLength} characters.");
        }

        var normalizedMessage = message?.Trim() ?? string.Empty;

        if (normalizedMessage.Length == 0)
        {
            throw new DomainValidationException("A validation issue message is required.");
        }

        if (normalizedMessage.Length > MessageMaxLength)
        {
            throw new DomainValidationException(
                $"A validation issue message cannot be longer than {MessageMaxLength} characters.");
        }

        var normalizedDocumentId = documentId == Guid.Empty ? null : documentId;
        var normalizedAssetId = assetId == Guid.Empty ? null : assetId;

        if (normalizedDocumentId is not null && normalizedAssetId is not null)
        {
            throw new DomainValidationException(
                "A validation issue cannot reference both a document and an asset.");
        }

        return new DatasetValidationIssue(
            validationRunId,
            severity,
            normalizedCode,
            normalizedMessage,
            normalizedDocumentId,
            normalizedAssetId);
    }
}
