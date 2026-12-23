using ZabanLab.Application.Common.Messaging;

namespace ZabanLab.Application.Modules.Identity.GetUserById;

/// <summary>
/// Reads one user account. An administrator can read any account; a user can read their own.
/// </summary>
public sealed record GetUserByIdQuery(Guid Id) : IQuery<UserProfileDto>;
