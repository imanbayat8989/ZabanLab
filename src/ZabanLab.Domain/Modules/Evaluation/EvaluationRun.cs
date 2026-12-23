using ZabanLab.Domain.Common;

namespace ZabanLab.Domain.Modules.Evaluation;

/// <summary>
/// Metrics for one evaluation of a model over a dataset.
/// </summary>
public sealed class EvaluationRun : AuditableEntity
{
    public const int DatasetNameMaxLength = 200;

    private EvaluationRun()
    {
    }

    private EvaluationRun(Guid aiModelId, Guid? projectId, string datasetName)
    {
        AiModelId = aiModelId;
        ProjectId = projectId;
        DatasetName = datasetName;
        Status = EvaluationStatus.Pending;
    }

    public Guid AiModelId { get; private set; }

    public Guid? ProjectId { get; private set; }

    public string DatasetName { get; private set; } = string.Empty;

    public EvaluationStatus Status { get; private set; }

    public decimal? Precision { get; private set; }

    public decimal? Recall { get; private set; }

    public decimal? F1Score { get; private set; }

    public DateTimeOffset? StartedAtUtc { get; private set; }

    public DateTimeOffset? CompletedAtUtc { get; private set; }

    public string? FailureReason { get; private set; }

    public static EvaluationRun Create(Guid aiModelId, Guid? projectId, string datasetName)
    {
        if (aiModelId == Guid.Empty)
        {
            throw new DomainValidationException("An evaluation must reference an AI model.");
        }

        if (string.IsNullOrWhiteSpace(datasetName))
        {
            throw new DomainValidationException("A dataset name is required.");
        }

        var trimmed = datasetName.Trim();

        if (trimmed.Length > DatasetNameMaxLength)
        {
            throw new DomainValidationException($"A dataset name cannot be longer than {DatasetNameMaxLength} characters.");
        }

        return new EvaluationRun(aiModelId, projectId, trimmed);
    }

    public void Start(DateTimeOffset startedAtUtc)
    {
        if (Status != EvaluationStatus.Pending)
        {
            throw new DomainException("Only a pending evaluation can start.");
        }

        Status = EvaluationStatus.Running;
        StartedAtUtc = startedAtUtc;
    }

    public void Complete(decimal precision, decimal recall, decimal f1Score, DateTimeOffset completedAtUtc)
    {
        if (Status != EvaluationStatus.Running)
        {
            throw new DomainException("Only a running evaluation can be completed.");
        }

        if (precision is < 0m or > 1m || recall is < 0m or > 1m || f1Score is < 0m or > 1m)
        {
            throw new DomainValidationException("Metrics must be between 0 and 1.");
        }

        Precision = precision;
        Recall = recall;
        F1Score = f1Score;
        Status = EvaluationStatus.Completed;
        CompletedAtUtc = completedAtUtc;
    }

    public void Fail(string reason)
    {
        Status = EvaluationStatus.Failed;
        FailureReason = string.IsNullOrWhiteSpace(reason) ? "Unknown failure." : reason.Trim();
    }
}
