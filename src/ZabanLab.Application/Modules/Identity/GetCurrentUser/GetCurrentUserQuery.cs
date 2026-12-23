using ZabanLab.Application.Common.Messaging;

namespace ZabanLab.Application.Modules.Identity.GetCurrentUser;

/// <summary>
/// Profile of the authenticated caller.
/// </summary>
public sealed record GetCurrentUserQuery : IQuery<UserProfileDto>;
