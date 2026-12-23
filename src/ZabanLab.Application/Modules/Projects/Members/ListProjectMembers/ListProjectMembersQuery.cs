using ZabanLab.Application.Common.Messaging;

namespace ZabanLab.Application.Modules.Projects.Members.ListProjectMembers;

/// <summary>
/// Lists the members of one project.
/// </summary>
public sealed record ListProjectMembersQuery(Guid ProjectId) : IQuery<IReadOnlyList<ProjectMemberDto>>;
