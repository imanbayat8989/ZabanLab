using ZabanLab.Application.Common.Messaging;

namespace ZabanLab.Application.Modules.Projects.CreateProject;

/// <summary>
/// Creates a research project for the current user.
/// </summary>
public sealed record CreateProjectCommand(
    string Name,
    string? Description,
    string? Objectives = null,
    string? Methodology = null) : ICommand<ProjectDto>;
