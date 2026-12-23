using ZabanLab.Application.Common.Messaging;
using ZabanLab.Shared.Contracts;

namespace ZabanLab.Application.Modules.Identity.ListUsers;

/// <summary>
/// Lists user accounts. Administrators only.
/// </summary>
public sealed record ListUsersQuery(int Page = 1, int PageSize = 20, string? Search = null)
    : IQuery<PagedResult<UserProfileDto>>;
