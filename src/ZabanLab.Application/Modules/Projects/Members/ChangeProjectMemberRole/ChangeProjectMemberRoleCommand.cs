using ZabanLab.Application.Common.Messaging;

namespace ZabanLab.Application.Modules.Projects.Members.ChangeProjectMemberRole;

/// <summary>
/// Changes the project role of one member. The owner row is immutable.
/// </summary>
public sealed record ChangeProjectMemberRoleCommand(
    Guid ProjectId,
    Guid UserId,
    string Role) : ICommand<ProjectMemberDto>;
