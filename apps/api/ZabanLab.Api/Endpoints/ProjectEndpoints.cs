using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Application.Modules.Projects.CreateProject;
using ZabanLab.Application.Modules.Projects.DeleteProject;
using ZabanLab.Application.Modules.Projects.GetProjectById;
using ZabanLab.Application.Modules.Projects.ListProjects;
using ZabanLab.Application.Modules.Projects.UpdateProject;
using ZabanLab.Infrastructure;
using ZabanLab.Shared.Contracts;

namespace ZabanLab.Api.Endpoints;

/// <summary>
/// Research project CRUD. Role policies protect the route; the handlers also enforce
/// ownership, so a researcher cannot touch another researcher's project.
/// </summary>
public static class ProjectEndpoints
{
    public static RouteGroupBuilder MapProjectEndpoints(this RouteGroupBuilder group)
    {
        var projects = group.MapGroup("/projects").WithTags("Projects");

        projects.MapPost("/", async (
                CreateProjectRequest request,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var project = await sender.SendAsync(
                    new CreateProjectCommand(
                        request.Name,
                        request.Description,
                        request.Objectives,
                        request.Methodology),
                    cancellationToken);

                return Results.Created($"/api/v1/projects/{project.Id}", project);
            })
            .RequireAuthorization(AuthorizationPolicies.ResearcherOnly)
            .WithName("CreateProject")
            .WithSummary("Creates a research project for the authenticated researcher.")
            .WithDescription("Researchers and administrators can create projects. Reviewers cannot.")
            .Produces<ProjectDto>(StatusCodes.Status201Created)
            .Produces<ApiResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status409Conflict);

        projects.MapGet("/", async (
                int? page,
                int? pageSize,
                string? status,
                string? search,
                string? sortBy,
                string? sortDirection,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var result = await sender.SendAsync(
                    new ListProjectsQuery(
                        page ?? 1,
                        pageSize ?? 20,
                        status,
                        search,
                        sortBy ?? "createdAtUtc",
                        sortDirection ?? "desc"),
                    cancellationToken);

                return Results.Ok(result);
            })
            .RequireAuthorization()
            .WithName("ListProjects")
            .WithSummary("Lists projects with pagination, filtering, search and sorting.")
            .WithDescription(
                "A researcher sees projects they own or belong to as a member. Reviewers and " +
                "administrators see all projects. Soft-deleted projects are excluded for everyone. " +
                "Filter with status, search by title, sort by name, status, createdAtUtc or updatedAtUtc.")
            .Produces<PagedResult<ProjectDto>>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized);

        projects.MapGet("/{id:guid}", async (
                Guid id,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var project = await sender.SendAsync(new GetProjectByIdQuery(id), cancellationToken);

                return Results.Ok(project);
            })
            .RequireAuthorization()
            .WithName("GetProjectById")
            .WithSummary("Returns one research project.")
            .WithDescription(
                "The owner, a project member, a reviewer or an administrator can read a project. " +
                "A soft-deleted project returns 404.")
            .Produces<ProjectDto>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound);

        projects.MapPut("/{id:guid}", async (
                Guid id,
                UpdateProjectRequest request,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var project = await sender.SendAsync(
                    new UpdateProjectCommand(
                        id,
                        request.Name,
                        request.Description,
                        request.Objectives,
                        request.Methodology,
                        request.Status),
                    cancellationToken);

                return Results.Ok(project);
            })
            .RequireAuthorization()
            .WithName("UpdateProject")
            .WithSummary("Replaces the content of a research project.")
            .WithDescription(
                "The owner, a Collaborator member or an administrator can edit content. Only the " +
                "owner or an administrator can change status. Content is read-only while UnderReview, " +
                "Approved or Archived. The optional status moves the project between Draft, Active and " +
                "Archived only; review states use the review endpoints.")
            .Produces<ProjectDto>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiResponse>(StatusCodes.Status409Conflict);

        projects.MapDelete("/{id:guid}", async (
                Guid id,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                await sender.SendAsync(new DeleteProjectCommand(id), cancellationToken);

                return Results.NoContent();
            })
            .RequireAuthorization()
            .WithName("DeleteProject")
            .WithSummary("Deletes a research project.")
            .WithDescription(
                "Only the owner or an administrator can delete a project. Deletion is a soft delete: " +
                "the project is hidden from normal endpoints, while members, reviews and activity stay " +
                "in the database for audit. An administrator can inspect deleted projects.")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound);

        return group;
    }
}

/// <summary>Body of <c>POST /api/v1/projects</c>.</summary>
public sealed record CreateProjectRequest(
    string Name,
    string? Description,
    string? Objectives,
    string? Methodology);

/// <summary>Body of <c>PUT /api/v1/projects/{id}</c>.</summary>
public sealed record UpdateProjectRequest(
    string Name,
    string? Description,
    string? Objectives,
    string? Methodology,
    string? Status);
