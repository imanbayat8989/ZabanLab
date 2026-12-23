using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Application.Modules.Projects.Audit.ListDeletedProjects;
using ZabanLab.Infrastructure;
using ZabanLab.Shared.Contracts;

namespace ZabanLab.Api.Endpoints;

/// <summary>
/// Administrator audit over soft-deleted projects.
/// </summary>
public static class ProjectAuditEndpoints
{
    public static RouteGroupBuilder MapProjectAuditEndpoints(this RouteGroupBuilder group)
    {
        var projects = group.MapGroup("/projects").WithTags("Project Audit");

        // Route has no conflict with GET /projects/{id:guid}: "deleted" is not a GUID.
        projects.MapGet("/deleted", async (
                int? page,
                int? pageSize,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var result = await sender.SendAsync(
                    new ListDeletedProjectsQuery(page ?? 1, pageSize ?? 20),
                    cancellationToken);

                return Results.Ok(result);
            })
            .RequireAuthorization(AuthorizationPolicies.AdministratorOnly)
            .WithName("ListDeletedProjects")
            .WithSummary("Lists soft-deleted research projects.")
            .WithDescription(
                "Administrators only. Deleted projects stay in the database, so their members, " +
                "reviews and activity are preserved for audit.")
            .Produces<PagedResult<DeletedProjectDto>>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden);

        return group;
    }
}
