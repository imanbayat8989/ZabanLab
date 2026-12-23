using ZabanLab.Application.Common.Messaging;

namespace ZabanLab.Application.Modules.Projects.UpdateProject;

/// <summary>
/// Replaces the editable content of a project. The owner or an administrator may call it.
/// </summary>
public sealed record UpdateProjectCommand(
    Guid Id,
    string Name,
    string? Description,
    string? Objectives,
    string? Methodology,
    string? Status) : ICommand<ProjectDto>;
