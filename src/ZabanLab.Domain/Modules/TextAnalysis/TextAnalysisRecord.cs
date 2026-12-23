using ZabanLab.Domain.Common;

namespace ZabanLab.Domain.Modules.TextAnalysis;

/// <summary>
/// One Persian text submitted for analysis, and the result when the AI service returns it.
/// </summary>
public sealed class TextAnalysisRecord : AuditableEntity
{
    public const int ContentMaxLength = 10000;

    private TextAnalysisRecord()
    {
    }

    private TextAnalysisRecord(Guid projectId, string content, AnalysisType type, Guid requestedByUserId)
    {
        ProjectId = projectId;
        Content = content;
        AnalysisType = type;
        RequestedByUserId = requestedByUserId;
        Status = AnalysisStatus.Pending;
    }

    public Guid ProjectId { get; private set; }

    public string Content { get; private set; } = string.Empty;

    public AnalysisType AnalysisType { get; private set; }

    public AnalysisStatus Status { get; private set; }

    public Guid RequestedByUserId { get; private set; }

    public Guid? AiModelId { get; private set; }

    public decimal? Confidence { get; private set; }

    public string? Label { get; private set; }

    public string? FailureReason { get; private set; }

    public DateTimeOffset? CompletedAtUtc { get; private set; }

    public static TextAnalysisRecord Create(Guid projectId, string content, AnalysisType type, Guid requestedByUserId)
    {
        if (projectId == Guid.Empty)
        {
            throw new DomainValidationException("An analysis must belong to a project.");
        }

        if (requestedByUserId == Guid.Empty)
        {
            throw new DomainValidationException("An analysis must have a requesting user.");
        }

        var trimmed = content?.Trim() ?? string.Empty;

        if (trimmed.Length == 0)
        {
            throw new DomainValidationException("Text to analyze is required.");
        }

        if (trimmed.Length > ContentMaxLength)
        {
            throw new DomainValidationException($"Text cannot be longer than {ContentMaxLength} characters.");
        }

        return new TextAnalysisRecord(projectId, trimmed, type, requestedByUserId);
    }

    public void MarkProcessing(Guid aiModelId)
    {
        if (Status is AnalysisStatus.Completed)
        {
            throw new DomainException("A completed analysis cannot start again.");
        }

        if (aiModelId == Guid.Empty)
        {
            throw new DomainValidationException("An AI model is required.");
        }

        AiModelId = aiModelId;
        Status = AnalysisStatus.Processing;
        FailureReason = null;
    }

    public void Complete(string label, decimal confidence, DateTimeOffset completedAtUtc)
    {
        if (Status != AnalysisStatus.Processing)
        {
            throw new DomainException("Only a processing analysis can be completed.");
        }

        if (confidence is < 0m or > 1m)
        {
            throw new DomainValidationException("Confidence must be between 0 and 1.");
        }

        Label = string.IsNullOrWhiteSpace(label) ? "unknown" : label.Trim();
        Confidence = confidence;
        Status = AnalysisStatus.Completed;
        CompletedAtUtc = completedAtUtc;
    }

    public void Fail(string reason)
    {
        if (Status is AnalysisStatus.Completed)
        {
            throw new DomainException("A completed analysis cannot fail.");
        }

        Status = AnalysisStatus.Failed;
        FailureReason = string.IsNullOrWhiteSpace(reason) ? "Unknown failure." : reason.Trim();
    }
}
