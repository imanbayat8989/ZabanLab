using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Domain.Modules.Identity;

namespace ZabanLab.Application.Modules.Identity.RegisterUser;

public sealed class RegisterUserCommandHandler : IRequestHandler<RegisterUserCommand, UserProfileDto>
{
    private readonly IUserAccountService _accounts;

    public RegisterUserCommandHandler(IUserAccountService accounts)
    {
        _accounts = accounts;
    }

    public async Task<UserProfileDto> Handle(RegisterUserCommand request, CancellationToken cancellationToken)
    {
        var email = request.Email.Trim();

        // Public registration can never grant an administrative role.
        var result = await _accounts.CreateAsync(
            email,
            request.DisplayName,
            request.Password,
            [RoleNames.Researcher],
            cancellationToken);

        if (!result.Succeeded)
        {
            if (result.HasError("DuplicateEmail") || result.HasError("DuplicateUserName"))
            {
                throw new ConflictException("An account with this email address already exists.");
            }

            throw new RequestValidationException(new Dictionary<string, string[]>
            {
                ["Password"] = result.Errors.Select(error => error.Description).ToArray()
            });
        }

        var account = await _accounts.FindByEmailAsync(email, cancellationToken)
            ?? throw new NotFoundException("User account", email);

        return account.ToProfileDto();
    }
}
