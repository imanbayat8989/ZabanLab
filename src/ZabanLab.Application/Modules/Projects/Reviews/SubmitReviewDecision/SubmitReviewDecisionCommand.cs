using ZabanLab.Application.Common.Messaging;

namespace ZabanLab.Application.Modules.Projects.Reviews.SubmitReviewDecision;

/// <summary>
/// Records the decision of the assigned reviewer: Approve or RequestChanges.
/// </summary>
public sealed record SubmitReviewDecisionCommand(
    Guid ProjectId,
    Guid ReviewId,
    string Decision,
    string? Comment = null) : ICommand<ProjectReviewDto>;
