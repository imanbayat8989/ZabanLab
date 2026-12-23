using ZabanLab.Application.Common.Messaging;

namespace ZabanLab.Application.Modules.Projects.Members.AddProjectMember;

/// <summary>
/// Adds a user to a project with an assignable project role.
/// </summary>
public sealed record AddProjectMemberCommand(
    Guid ProjectId,
    Guid UserId,
    string Role) : ICommand<ProjectMemberDto>;
