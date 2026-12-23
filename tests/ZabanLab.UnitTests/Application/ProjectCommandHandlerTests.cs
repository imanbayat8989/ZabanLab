using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Application.Modules.Projects.DeleteProject;
using ZabanLab.Application.Modules.Projects.ListProjects;
using ZabanLab.Application.Modules.Projects.UpdateProject;
using ZabanLab.Domain.Common;
using ZabanLab.Domain.Modules.Identity;
using ZabanLab.Domain.Modules.Projects;
using ZabanLab.UnitTests.TestDoubles;

namespace ZabanLab.UnitTests.Application;

public sealed class ProjectCommandHandlerTests
{
    private readonly InMemoryResearchProjectRepository _projects = new();
    private readonly Guid _ownerId = Guid.CreateVersion7();
    private readonly Guid _otherResearcherId = Guid.CreateVersion7();
    private readonly ResearchProject _project;

    public ProjectCommandHandlerTests()
    {
        _project = ResearchProject.Create("Persian hate speech", "First study", _ownerId);
        _projects.Projects.FirstOrDefault(); // keep the analyzer quiet about unused members
        _projects.AddAsync(_project).GetAwaiter().GetResult();
    }

    private static FakeCurrentUser User(Guid id, params string[] roles) =>
        new() { UserId = id, Roles = new HashSet<string>(roles, StringComparer.Ordinal) };

    [Fact]
    public async Task Update_OwnerCanChangeContentAndStatus()
    {
        var handler = new UpdateProjectCommandHandler(_projects, User(_ownerId, RoleNames.Researcher));

        var dto = await handler.Handle(
            new UpdateProjectCommand(
                _project.Id,
                "Persian hate speech v2",
                "Second study",
                "Measure toxicity",
                "Annotated tweets",
                "Active"),
            CancellationToken.None);

        Assert.Equal("Persian hate speech v2", dto.Name);
        Assert.Equal("Measure toxicity", dto.Objectives);
        Assert.Equal("Annotated tweets", dto.Methodology);
        Assert.Equal("Active", dto.Status);
    }

    [Fact]
    public async Task Update_OtherResearcherIsForbidden()
    {
        var handler = new UpdateProjectCommandHandler(_projects, User(_otherResearcherId, RoleNames.Researcher));

        await Assert.ThrowsAsync<ForbiddenException>(() => handler.Handle(
            new UpdateProjectCommand(_project.Id, "Hijacked", null, null, null, null),
            CancellationToken.None));
    }

    [Fact]
    public async Task Update_AdministratorCanChangeAnyProject()
    {
        var handler = new UpdateProjectCommandHandler(_projects, User(Guid.CreateVersion7(), RoleNames.Administrator));

        var dto = await handler.Handle(
            new UpdateProjectCommand(_project.Id, "Curated by admin", null, null, null, "Active"),
            CancellationToken.None);

        Assert.Equal("Curated by admin", dto.Name);
        Assert.Equal("Active", dto.Status);
    }

    [Fact]
    public async Task Update_ArchivedProjectCannotBeChanged()
    {
        _project.Archive();

        var handler = new UpdateProjectCommandHandler(_projects, User(_ownerId, RoleNames.Researcher));

        await Assert.ThrowsAsync<DomainException>(() => handler.Handle(
            new UpdateProjectCommand(_project.Id, "Renamed", null, null, null, null),
            CancellationToken.None));
    }

    [Fact]
    public async Task Update_RejectsDuplicateNameOfTheSameOwner()
    {
        await _projects.AddAsync(ResearchProject.Create("Second project", null, _ownerId));

        var handler = new UpdateProjectCommandHandler(_projects, User(_ownerId, RoleNames.Researcher));

        await Assert.ThrowsAsync<ConflictException>(() => handler.Handle(
            new UpdateProjectCommand(_project.Id, "Second project", null, null, null, null),
            CancellationToken.None));
    }

    [Fact]
    public async Task Delete_OtherResearcherIsForbidden()
    {
        var handler = new DeleteProjectCommandHandler(_projects, User(_otherResearcherId, RoleNames.Researcher));

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            handler.Handle(new DeleteProjectCommand(_project.Id), CancellationToken.None));

        Assert.Single(_projects.Projects);
    }

    [Fact]
    public async Task Delete_OwnerRemovesTheProject()
    {
        var handler = new DeleteProjectCommandHandler(_projects, User(_ownerId, RoleNames.Researcher));

        await handler.Handle(new DeleteProjectCommand(_project.Id), CancellationToken.None);

        Assert.Empty(_projects.Projects);
    }

    [Fact]
    public async Task Delete_MissingProjectReturnsNotFound()
    {
        var handler = new DeleteProjectCommandHandler(_projects, User(_ownerId, RoleNames.Researcher));

        await Assert.ThrowsAsync<NotFoundException>(() =>
            handler.Handle(new DeleteProjectCommand(Guid.CreateVersion7()), CancellationToken.None));
    }

    [Fact]
    public async Task List_ResearcherSeesOnlyOwnProjects()
    {
        await _projects.AddAsync(ResearchProject.Create("Other project", null, _otherResearcherId));

        var handler = new ListProjectsQueryHandler(_projects, User(_ownerId, RoleNames.Researcher));

        var page = await handler.Handle(new ListProjectsQuery(), CancellationToken.None);

        Assert.Single(page.Items);
        Assert.Equal(_project.Id, page.Items[0].Id);
    }

    [Fact]
    public async Task List_ReviewerSeesEveryProject()
    {
        await _projects.AddAsync(ResearchProject.Create("Other project", null, _otherResearcherId));

        var handler = new ListProjectsQueryHandler(_projects, User(Guid.CreateVersion7(), RoleNames.Reviewer));

        var page = await handler.Handle(new ListProjectsQuery(), CancellationToken.None);

        Assert.Equal(2, page.Items.Count);
    }

    [Fact]
    public async Task List_FiltersByStatusAndSearch()
    {
        var active = ResearchProject.Create("Toxicity benchmark", null, _ownerId);
        active.Activate();
        await _projects.AddAsync(active);

        var handler = new ListProjectsQueryHandler(_projects, User(_ownerId, RoleNames.Researcher));

        var byStatus = await handler.Handle(new ListProjectsQuery(Status: "Active"), CancellationToken.None);
        Assert.Single(byStatus.Items);

        var bySearch = await handler.Handle(new ListProjectsQuery(Search: "hate"), CancellationToken.None);
        Assert.Single(bySearch.Items);
        Assert.Equal("Persian hate speech", bySearch.Items[0].Name);
    }

    [Fact]
    public async Task List_RequiresAuthentication()
    {
        var handler = new ListProjectsQueryHandler(_projects, new FakeCurrentUser { UserId = null });

        await Assert.ThrowsAsync<UnauthorizedException>(() =>
            handler.Handle(new ListProjectsQuery(), CancellationToken.None));
    }
}
