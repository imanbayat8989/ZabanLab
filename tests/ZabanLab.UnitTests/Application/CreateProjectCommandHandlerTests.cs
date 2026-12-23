using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Modules.Projects.CreateProject;
using ZabanLab.Domain.Modules.Projects;
using ZabanLab.UnitTests.TestDoubles;

namespace ZabanLab.UnitTests.Application;

public sealed class CreateProjectCommandHandlerTests
{
    private readonly InMemoryResearchProjectRepository _repository = new();
    private readonly InMemoryProjectMemberRepository _members = new();
    private readonly InMemoryProjectActivityRepository _activities = new();
    private readonly InMemoryProjectWorkflowExecutor _workflow = new();
    private readonly FixedClock _clock = FixedClock.Default;

    private CreateProjectCommandHandler Handler(FakeCurrentUser user) =>
        new(_repository, _members, _activities, _workflow, user, _clock);

    [Fact]
    public async Task Handle_CreatesProjectForCurrentUser()
    {
        var user = new FakeCurrentUser();
        var handler = Handler(user);

        var dto = await handler.Handle(
            new CreateProjectCommand("Toxicity benchmark", "Persian tweets"),
            CancellationToken.None);

        Assert.Equal("Toxicity benchmark", dto.Name);
        Assert.Equal("Draft", dto.Status);
        Assert.Equal(user.UserId, dto.OwnerId);
        Assert.Single(_repository.Projects);

        var owner = Assert.Single(_members.Members);
        Assert.Equal(ProjectRole.Owner, owner.Role);
        Assert.Equal(user.UserId, owner.UserId);
        Assert.Contains(_activities.Activities, activity =>
            activity.Type == ProjectActivityType.ProjectCreated);
    }

    [Fact]
    public async Task Handle_RejectsDuplicateNameForSameOwner()
    {
        var handler = Handler(new FakeCurrentUser());

        await handler.Handle(new CreateProjectCommand("Shared name", null), CancellationToken.None);

        await Assert.ThrowsAsync<ConflictException>(() =>
            handler.Handle(new CreateProjectCommand("shared name ", null), CancellationToken.None));
    }

    [Fact]
    public async Task Handle_RequiresAuthenticatedUser()
    {
        var handler = Handler(new FakeCurrentUser { UserId = null });

        await Assert.ThrowsAsync<UnauthorizedException>(() =>
            handler.Handle(new CreateProjectCommand("Project", null), CancellationToken.None));
    }
}
