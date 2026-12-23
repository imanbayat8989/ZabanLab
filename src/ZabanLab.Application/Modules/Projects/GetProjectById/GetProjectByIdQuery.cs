using ZabanLab.Application.Common.Messaging;

namespace ZabanLab.Application.Modules.Projects.GetProjectById;

/// <summary>
/// Reads one project by its identifier.
/// </summary>
public sealed record GetProjectByIdQuery(Guid Id) : IQuery<ProjectDto>;
