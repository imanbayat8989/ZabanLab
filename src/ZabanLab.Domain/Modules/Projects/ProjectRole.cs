namespace ZabanLab.Domain.Modules.Projects;

/// <summary>
/// Role of a user inside one research project. It is separate from the global role.
/// </summary>
public enum ProjectRole
{
    Owner = 0,
    Collaborator = 1,
    Reviewer = 2,
    Viewer = 3
}
