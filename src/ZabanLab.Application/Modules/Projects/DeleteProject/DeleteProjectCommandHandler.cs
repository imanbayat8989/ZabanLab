using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Domain.Modules.Identity;
using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.Application.Modules.Projects.DeleteProject;

public sealed class DeleteProjectCommandHandler : IRequestHandler<DeleteProjectCommand, Unit>
{
    private readonly IResearchProjectRepository _projects;
    private readonly ICurrentUser _currentUser;

    public DeleteProjectCommandHandler(IResearchProjectRepository projects, ICurrentUser currentUser)
    {
        _projects = projects;
        _currentUser = currentUser;
    }

    public async Task<Unit> Handle(DeleteProjectCommand request, CancellationToken cancellationToken)
    {
        var userId = _currentUser.UserId
            ?? throw new UnauthorizedException("An authenticated user is required.");

        var project = await _projects.GetByIdAsync(request.Id, cancellationToken)
            ?? throw new NotFoundException("Research project", request.Id);

        var isAdministrator = _currentUser.IsInRole(RoleNames.Administrator);

        if (!ProjectAccessRules.CanDelete(project, userId, isAdministrator))
        {
            throw new ForbiddenException("You are not allowed to delete this project.");
        }

        await _projects.DeleteAsync(project, cancellationToken);

        return Unit.Value;
    }
}
