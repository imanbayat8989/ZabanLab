using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Shared.Contracts;

namespace ZabanLab.Application.Modules.Identity.ListUsers;

public sealed class ListUsersQueryHandler : IRequestHandler<ListUsersQuery, PagedResult<UserProfileDto>>
{
    private readonly IUserAccountService _accounts;
    private readonly ICurrentUser _currentUser;

    public ListUsersQueryHandler(IUserAccountService accounts, ICurrentUser currentUser)
    {
        _accounts = accounts;
        _currentUser = currentUser;
    }

    public async Task<PagedResult<UserProfileDto>> Handle(ListUsersQuery request, CancellationToken cancellationToken)
    {
        IdentityAuthorization.RequireAdministrator(_currentUser);

        var (items, totalCount) = await _accounts.ListAsync(
            request.Page,
            request.PageSize,
            request.Search,
            cancellationToken);

        return new PagedResult<UserProfileDto>(
            items.Select(account => account.ToProfileDto()).ToArray(),
            request.Page,
            request.PageSize,
            totalCount);
    }
}
