using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Domain.Modules.Identity;

namespace ZabanLab.Application.Modules.Identity.GetUserById;

public sealed class GetUserByIdQueryHandler : IRequestHandler<GetUserByIdQuery, UserProfileDto>
{
    private readonly IUserAccountService _accounts;
    private readonly ICurrentUser _currentUser;

    public GetUserByIdQueryHandler(IUserAccountService accounts, ICurrentUser currentUser)
    {
        _accounts = accounts;
        _currentUser = currentUser;
    }

    public async Task<UserProfileDto> Handle(GetUserByIdQuery request, CancellationToken cancellationToken)
    {
        var callerId = IdentityAuthorization.RequireAuthenticatedUser(_currentUser);

        if (request.Id != callerId && !_currentUser.IsInRole(RoleNames.Administrator))
        {
            throw new ForbiddenException("Only an administrator can read another account.");
        }

        var account = await _accounts.FindByIdAsync(request.Id, cancellationToken)
            ?? throw new NotFoundException("User account", request.Id);

        return account.ToProfileDto();
    }
}
