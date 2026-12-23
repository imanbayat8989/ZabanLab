using ZabanLab.Application.Common.Messaging;

namespace ZabanLab.Application.Modules.Identity.UpdateProfile;

/// <summary>
/// Updates the profile of the authenticated caller.
/// </summary>
public sealed record UpdateProfileCommand(string DisplayName) : ICommand<UserProfileDto>;
