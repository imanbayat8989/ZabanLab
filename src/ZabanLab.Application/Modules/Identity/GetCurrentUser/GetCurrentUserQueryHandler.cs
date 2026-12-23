using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;

namespace ZabanLab.Application.Modules.Identity.GetCurrentUser;

public sealed class GetCurrentUserQueryHandler : IRequestHandler<GetCurrentUserQuery, UserProfileDto>
{
    private readonly IUserAccountService _accounts;
    private readonly ICurrentUser _currentUser;

    public GetCurrentUserQueryHandler(IUserAccountService accounts, ICurrentUser currentUser)
    {
        _accounts = accounts;
        _currentUser = currentUser;
    }

    public async Task<UserProfileDto> Handle(GetCurrentUserQuery request, CancellationToken cancellationToken)
    {
        var userId = IdentityAuthorization.RequireAuthenticatedUser(_currentUser);

        var account = await _accounts.FindByIdAsync(userId, cancellationToken)
            ?? throw new UnauthorizedException("The account no longer exists.");

        return account.ToProfileDto();
    }
}
