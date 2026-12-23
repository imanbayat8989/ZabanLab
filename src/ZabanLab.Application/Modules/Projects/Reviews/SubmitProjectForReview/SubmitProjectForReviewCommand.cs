using ZabanLab.Application.Common.Messaging;

namespace ZabanLab.Application.Modules.Projects.Reviews.SubmitProjectForReview;

/// <summary>
/// Starts a new review round for a project. The owner or an administrator may call it.
/// </summary>
public sealed record SubmitProjectForReviewCommand(Guid ProjectId) : ICommand<ProjectDto>;
