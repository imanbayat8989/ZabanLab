using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.Application.Modules.Projects;

/// <summary>
/// Public shape of one project membership.
/// </summary>
public sealed record ProjectMemberDto(
    Guid Id,
    Guid ProjectId,
    Guid UserId,
    string DisplayName,
    string Email,
    string Role,
    DateTimeOffset CreatedAtUtc);

internal static class ProjectMemberMappings
{
    public static ProjectMemberDto ToDto(this ProjectMember member, string? displayName, string? email) =>
        new(
            member.Id,
            member.ProjectId,
            member.UserId,
            displayName ?? string.Empty,
            email ?? string.Empty,
            member.Role.ToString(),
            member.CreatedAtUtc);
}
