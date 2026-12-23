using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Application.Modules.Projects.Activity.GetProjectActivity;
using ZabanLab.Shared.Contracts;

namespace ZabanLab.Api.Endpoints;

/// <summary>
/// Project audit history.
/// </summary>
public static class ProjectActivityEndpoints
{
    public static RouteGroupBuilder MapProjectActivityEndpoints(this RouteGroupBuilder group)
    {
        var projects = group.MapGroup("/projects").WithTags("Project Activity");

        projects.MapGet("/{projectId:guid}/activity", async (
                Guid projectId,
                int? page,
                int? pageSize,
                bool? includeDeleted,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var result = await sender.SendAsync(
                    new GetProjectActivityQuery(
                        projectId,
                        page ?? 1,
                        pageSize ?? 20,
                        includeDeleted ?? false),
                    cancellationToken);

                return Results.Ok(result);
            })
            .RequireAuthorization()
            .WithName("GetProjectActivity")
            .WithSummary("Lists the audit history of a project.")
            .WithDescription(
                "Administrators and project members can read activity. A global Reviewer who is not " +
                "a project member receives 403. Administrator audit can read a deleted project with " +
                "includeDeleted=true; other callers receive 403.")
            .Produces<PagedResult<ProjectActivityDto>>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound);

        return group;
    }
}
