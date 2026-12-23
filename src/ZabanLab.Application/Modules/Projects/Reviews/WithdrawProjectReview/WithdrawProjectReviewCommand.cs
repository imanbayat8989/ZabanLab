using ZabanLab.Application.Common.Messaging;

namespace ZabanLab.Application.Modules.Projects.Reviews.WithdrawProjectReview;

/// <summary>
/// Withdraws the current review round and returns the project to Active.
/// </summary>
public sealed record WithdrawProjectReviewCommand(Guid ProjectId) : ICommand<ProjectDto>;
