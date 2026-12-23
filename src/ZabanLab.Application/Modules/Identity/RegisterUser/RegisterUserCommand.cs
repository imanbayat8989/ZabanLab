using ZabanLab.Application.Common.Messaging;

namespace ZabanLab.Application.Modules.Identity.RegisterUser;

/// <summary>
/// Registers a public user. Public registration always assigns the Researcher role.
/// </summary>
public sealed record RegisterUserCommand(string Email, string Password, string DisplayName)
    : ICommand<UserProfileDto>;
