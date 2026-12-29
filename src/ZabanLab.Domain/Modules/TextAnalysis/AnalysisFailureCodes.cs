namespace ZabanLab.Domain.Modules.TextAnalysis;

/// <summary>
/// Stable failure codes stored on failed analysis runs and document results.
/// The values never contain document text or service secrets.
/// </summary>
public static class AnalysisFailureCodes
{
    public const string InvalidConfiguration = "analysis.invalid_configuration";

    public const string InvalidMetadata = "analysis.invalid_metadata";

    public const string InputChanged = "analysis.input_changed";

    public const string LegacySnapshotUnavailable = "analysis.legacy_snapshot_unavailable";

    public const string ContractMismatch = "analysis.contract_mismatch";

    public const string ResultIntegrityFailed = "analysis.result_integrity_failed";

    public const string ExternalServiceFailed = "analysis.external_service_failed";

    public const string DocumentProcessingFailed = "analysis.document_processing_failed";

    public const string ProcessingFailed = "analysis.processing_failed";
}
