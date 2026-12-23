using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;

namespace ZabanLab.Application.Modules.Identity.UpdateProfile;

public sealed class UpdateProfileCommandHandler : IRequestHandler<UpdateProfileCommand, UserProfileDto>
{
    private readonly IUserAccountService _accounts;
    private readonly ICurrentUser _currentUser;

    public UpdateProfileCommandHandler(IUserAccountService accounts, ICurrentUser currentUser)
    {
        _accounts = accounts;
        _currentUser = currentUser;
    }

    public async Task<UserProfileDto> Handle(UpdateProfileCommand request, CancellationToken cancellationToken)
    {
        var userId = IdentityAuthorization.RequireAuthenticatedUser(_currentUser);

        var result = await _accounts.UpdateProfileAsync(
            userId,
            request.DisplayName,
            cancellationToken);

        if (!result.Succeeded)
        {
            throw new RequestValidationException(new Dictionary<string, string[]>
            {
                ["DisplayName"] = result.Errors.Select(error => error.Description).ToArray()
            });
        }

        var account = await _accounts.FindByIdAsync(userId, cancellationToken)
            ?? throw new UnauthorizedException("The account no longer exists.");

        return account.ToProfileDto();
    }
}
