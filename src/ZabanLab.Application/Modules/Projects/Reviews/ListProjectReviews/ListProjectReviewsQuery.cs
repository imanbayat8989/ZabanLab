using ZabanLab.Application.Common.Messaging;

namespace ZabanLab.Application.Modules.Projects.Reviews.ListProjectReviews;

/// <summary>
/// Lists review assignments of a project. An administrator can include deleted projects
/// with <see cref="IncludeDeleted"/>.
/// </summary>
public sealed record ListProjectReviewsQuery(
    Guid ProjectId,
    int? Round = null,
    bool IncludeDeleted = false) : IQuery<IReadOnlyList<ProjectReviewDto>>;
