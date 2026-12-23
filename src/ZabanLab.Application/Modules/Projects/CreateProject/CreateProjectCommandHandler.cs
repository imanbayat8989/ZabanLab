using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.Application.Modules.Projects.CreateProject;

public sealed class CreateProjectCommandHandler : IRequestHandler<CreateProjectCommand, ProjectDto>
{
    private readonly IResearchProjectRepository _projects;
    private readonly ICurrentUser _currentUser;

    public CreateProjectCommandHandler(IResearchProjectRepository projects, ICurrentUser currentUser)
    {
        _projects = projects;
        _currentUser = currentUser;
    }

    public async Task<ProjectDto> Handle(CreateProjectCommand request, CancellationToken cancellationToken)
    {
        if (_currentUser.UserId is not { } ownerId)
        {
            throw new UnauthorizedException("An authenticated user is required to create a project.");
        }

        var project = ResearchProject.Create(
            request.Name,
            request.Description,
            ownerId,
            request.Objectives,
            request.Methodology);

        if (await _projects.NameExistsForOwnerAsync(project.Name, ownerId, null, cancellationToken))
        {
            throw new ConflictException($"The user already has a project named '{project.Name}'.");
        }

        await _projects.AddAsync(project, cancellationToken);

        return project.ToDto();
    }
}
