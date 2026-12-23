using ZabanLab.Application.Common.Messaging;

namespace ZabanLab.Application.Modules.Projects.Members.RemoveProjectMember;

/// <summary>
/// Removes one member from a project. The owner row cannot be removed.
/// </summary>
public sealed record RemoveProjectMemberCommand(Guid ProjectId, Guid UserId) : ICommand<Unit>;
