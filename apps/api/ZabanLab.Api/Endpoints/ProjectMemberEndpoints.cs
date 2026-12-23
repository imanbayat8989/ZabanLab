using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Application.Modules.Projects.Members.AddProjectMember;
using ZabanLab.Application.Modules.Projects.Members.ChangeProjectMemberRole;
using ZabanLab.Application.Modules.Projects.Members.ListProjectMembers;
using ZabanLab.Application.Modules.Projects.Members.RemoveProjectMember;
using ZabanLab.Shared.Contracts;

namespace ZabanLab.Api.Endpoints;

/// <summary>
/// Project membership management. Handlers enforce project-level permissions.
/// </summary>
public static class ProjectMemberEndpoints
{
    public static RouteGroupBuilder MapProjectMemberEndpoints(this RouteGroupBuilder group)
    {
        var projects = group.MapGroup("/projects").WithTags("Project Members");

        projects.MapGet("/{projectId:guid}/members", async (
                Guid projectId,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var members = await sender.SendAsync(
                    new ListProjectMembersQuery(projectId),
                    cancellationToken);

                return Results.Ok(members);
            })
            .RequireAuthorization()
            .WithName("ListProjectMembers")
            .WithSummary("Lists the members of a project.")
            .WithDescription(
                "Administrators and members of the project can read the member list. " +
                "A global Reviewer who is not a project member receives 403.")
            .Produces<IReadOnlyList<ProjectMemberDto>>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound);

        projects.MapPost("/{projectId:guid}/members", async (
                Guid projectId,
                AddProjectMemberRequest request,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var member = await sender.SendAsync(
                    new AddProjectMemberCommand(projectId, request.UserId, request.Role),
                    cancellationToken);

                return Results.Created(
                    $"/api/v1/projects/{projectId}/members/{member.UserId}",
                    member);
            })
            .RequireAuthorization()
            .WithName("AddProjectMember")
            .WithSummary("Adds a user to a project.")
            .WithDescription(
                "Only the project owner or an administrator can add members. Collaborator needs the " +
                "global Researcher or Administrator role; Reviewer needs the global Reviewer role; " +
                "Viewer needs an active account. The owner role cannot be assigned, and a caller " +
                "cannot assign themselves as Reviewer.")
            .Produces<ProjectMemberDto>(StatusCodes.Status201Created)
            .Produces<ApiResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiResponse>(StatusCodes.Status409Conflict);

        projects.MapPut("/{projectId:guid}/members/{userId:guid}", async (
                Guid projectId,
                Guid userId,
                ChangeProjectMemberRoleRequest request,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var member = await sender.SendAsync(
                    new ChangeProjectMemberRoleCommand(projectId, userId, request.Role),
                    cancellationToken);

                return Results.Ok(member);
            })
            .RequireAuthorization()
            .WithName("ChangeProjectMemberRole")
            .WithSummary("Changes the project role of one member.")
            .WithDescription(
                "Only the project owner or an administrator can change roles. The owner row is " +
                "immutable. A Reviewer with a pending review cannot be removed or demoted. " +
                "A caller cannot assign themselves as Reviewer.")
            .Produces<ProjectMemberDto>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiResponse>(StatusCodes.Status409Conflict);

        projects.MapDelete("/{projectId:guid}/members/{userId:guid}", async (
                Guid projectId,
                Guid userId,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                await sender.SendAsync(
                    new RemoveProjectMemberCommand(projectId, userId),
                    cancellationToken);

                return Results.NoContent();
            })
            .RequireAuthorization()
            .WithName("RemoveProjectMember")
            .WithSummary("Removes a member from a project.")
            .WithDescription(
                "Only the project owner or an administrator can remove members. The owner cannot " +
                "be removed. A Reviewer with a pending review cannot be removed or demoted.")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiResponse>(StatusCodes.Status409Conflict);

        return group;
    }
}

/// <summary>Body of <c>POST /api/v1/projects/{projectId}/members</c>.</summary>
public sealed record AddProjectMemberRequest(Guid UserId, string Role);

/// <summary>Body of <c>PUT /api/v1/projects/{projectId}/members/{userId}</c>.</summary>
public sealed record ChangeProjectMemberRoleRequest(string Role);
