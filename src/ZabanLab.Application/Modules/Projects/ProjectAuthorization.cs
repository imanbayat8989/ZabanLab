using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Domain.Modules.Identity;
using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.Application.Modules.Projects;

/// <summary>
/// Shared project-level authorization rules used by all project handlers.
/// </summary>
internal static class ProjectAuthorization
{
    public static Guid RequireAuthenticatedUser(ICurrentUser currentUser) =>
        currentUser.UserId ?? throw new UnauthorizedException("An authenticated user is required.");

    public static bool IsAdministrator(ICurrentUser currentUser) =>
        currentUser.IsInRole(RoleNames.Administrator);

    public static bool IsGlobalReviewer(ICurrentUser currentUser) =>
        currentUser.IsInRole(RoleNames.Reviewer);

    public static ProjectRole? ResolveRole(ResearchProject project, Guid userId, ProjectMember? membership) =>
        project.OwnerId == userId ? ProjectRole.Owner : membership?.Role;

    public static async Task<ProjectMember?> FindMembershipAsync(
        IProjectMemberRepository members,
        Guid projectId,
        Guid userId,
        CancellationToken cancellationToken)
    {
        return await members.GetAsync(projectId, userId, cancellationToken);
    }

    public static void RequirePermission(
        ResearchProject project,
        ICurrentUser currentUser,
        Guid userId,
        ProjectRole? role,
        ProjectPermission permission,
        string message)
    {
        var allowed = ProjectAccessRules.HasPermission(
            project,
            userId,
            IsAdministrator(currentUser),
            IsGlobalReviewer(currentUser),
            role,
            permission);

        if (!allowed)
        {
            throw new ForbiddenException(message);
        }
    }

    public static void EnsureMembershipMutable(ResearchProject project)
    {
        if (project.Status == ProjectStatus.Archived)
        {
            throw new ConflictException("An archived project cannot change members.");
        }
    }

    public static bool IsEligibleReviewerAccount(UserAccount? account) =>
        account is { IsActive: true } &&
        account.Roles.Contains(RoleNames.Reviewer, StringComparer.Ordinal);

    public static void ValidateAssignableRole(ProjectRole role, UserAccount account)
    {
        if (!account.IsActive)
        {
            throw new RequestValidationException(new Dictionary<string, string[]>
            {
                ["UserId"] = ["The user account is not active."]
            });
        }

        var hasRole = role switch
        {
            ProjectRole.Collaborator =>
                account.Roles.Contains(RoleNames.Researcher, StringComparer.Ordinal) ||
                account.Roles.Contains(RoleNames.Administrator, StringComparer.Ordinal),
            ProjectRole.Reviewer =>
                account.Roles.Contains(RoleNames.Reviewer, StringComparer.Ordinal),
            ProjectRole.Viewer => true,
            _ => false
        };

        if (!hasRole)
        {
            var message = role switch
            {
                ProjectRole.Collaborator =>
                    "A project Collaborator must hold the global Researcher or Administrator role.",
                ProjectRole.Reviewer =>
                    "A project Reviewer must hold the global Reviewer role.",
                _ => "The project role is not valid for this account."
            };

            throw new RequestValidationException(new Dictionary<string, string[]>
            {
                ["Role"] = [message]
            });
        }
    }
}

internal static class ProjectRequestParsing
{
    public static ProjectRole ParseAssignableRole(string? value)
    {
        if (!string.IsNullOrWhiteSpace(value) &&
            Enum.TryParse<ProjectRole>(value, ignoreCase: true, out var role) &&
            Enum.IsDefined(role) &&
            role != ProjectRole.Owner)
        {
            return role;
        }

        throw new RequestValidationException(new Dictionary<string, string[]>
        {
            ["Role"] = ["The role must be one of: Collaborator, Reviewer, Viewer."]
        });
    }

    public static ReviewStatus? ParseReviewStatus(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (Enum.TryParse<ReviewStatus>(value, ignoreCase: true, out var status) && Enum.IsDefined(status))
        {
            return status;
        }

        throw new RequestValidationException(new Dictionary<string, string[]>
        {
            ["Status"] = [$"The status must be one of: {string.Join(", ", Enum.GetNames<ReviewStatus>())}."]
        });
    }
}
