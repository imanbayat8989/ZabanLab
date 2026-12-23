using ZabanLab.Application.Common.Messaging;

namespace ZabanLab.Application.Modules.Projects.DeleteProject;

/// <summary>
/// Deletes a project. The owner or an administrator may call it.
/// </summary>
public sealed record DeleteProjectCommand(Guid Id) : ICommand<Unit>;
