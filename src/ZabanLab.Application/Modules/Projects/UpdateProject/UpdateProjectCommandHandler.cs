using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Domain.Modules.Identity;
using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.Application.Modules.Projects.UpdateProject;

public sealed class UpdateProjectCommandHandler : IRequestHandler<UpdateProjectCommand, ProjectDto>
{
    private readonly IResearchProjectRepository _projects;
    private readonly ICurrentUser _currentUser;

    public UpdateProjectCommandHandler(IResearchProjectRepository projects, ICurrentUser currentUser)
    {
        _projects = projects;
        _currentUser = currentUser;
    }

    public async Task<ProjectDto> Handle(UpdateProjectCommand request, CancellationToken cancellationToken)
    {
        var userId = _currentUser.UserId
            ?? throw new UnauthorizedException("An authenticated user is required.");

        var project = await _projects.GetByIdAsync(request.Id, cancellationToken)
            ?? throw new NotFoundException("Research project", request.Id);

        var isAdministrator = _currentUser.IsInRole(RoleNames.Administrator);

        if (!ProjectAccessRules.CanEdit(project, userId, isAdministrator))
        {
            throw new ForbiddenException("You are not allowed to change this project.");
        }

        project.UpdateDetails(
            request.Name,
            request.Description,
            request.Objectives,
            request.Methodology);

        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            project.ChangeStatus(Enum.Parse<ProjectStatus>(request.Status, ignoreCase: true));
        }

        if (await _projects.NameExistsForOwnerAsync(
                project.Name,
                project.OwnerId,
                project.Id,
                cancellationToken))
        {
            throw new ConflictException($"The owner already has a project named '{project.Name}'.");
        }

        await _projects.UpdateAsync(project, cancellationToken);

        return project.ToDto();
    }
}
