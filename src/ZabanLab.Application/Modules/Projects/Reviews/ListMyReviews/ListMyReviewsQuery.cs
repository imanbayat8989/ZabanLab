using ZabanLab.Application.Common.Messaging;
using ZabanLab.Shared.Contracts;

namespace ZabanLab.Application.Modules.Projects.Reviews.ListMyReviews;

/// <summary>
/// Lists the projects and rounds where the authenticated Reviewer has an assignment.
/// </summary>
public sealed record ListMyReviewsQuery(
    string? Status = null,
    int Page = 1,
    int PageSize = 20) : IQuery<PagedResult<ProjectReviewDto>>;
