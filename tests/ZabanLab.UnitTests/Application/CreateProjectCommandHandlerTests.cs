using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Modules.Projects.CreateProject;
using ZabanLab.UnitTests.TestDoubles;

namespace ZabanLab.UnitTests.Application;

public sealed class CreateProjectCommandHandlerTests
{
    [Fact]
    public async Task Handle_CreatesProjectForCurrentUser()
    {
        var repository = new InMemoryResearchProjectRepository();
        var user = new FakeCurrentUser();
        var handler = new CreateProjectCommandHandler(repository, user);

        var dto = await handler.Handle(
            new CreateProjectCommand("Toxicity benchmark", "Persian tweets"),
            CancellationToken.None);

        Assert.Equal("Toxicity benchmark", dto.Name);
        Assert.Equal("Draft", dto.Status);
        Assert.Equal(user.UserId, dto.OwnerId);
        Assert.Single(repository.Projects);
    }

    [Fact]
    public async Task Handle_RejectsDuplicateNameForSameOwner()
    {
        var repository = new InMemoryResearchProjectRepository();
        var handler = new CreateProjectCommandHandler(repository, new FakeCurrentUser());

        await handler.Handle(new CreateProjectCommand("Shared name", null), CancellationToken.None);

        await Assert.ThrowsAsync<ConflictException>(() =>
            handler.Handle(new CreateProjectCommand("shared name ", null), CancellationToken.None));
    }

    [Fact]
    public async Task Handle_RequiresAuthenticatedUser()
    {
        var handler = new CreateProjectCommandHandler(
            new InMemoryResearchProjectRepository(),
            new FakeCurrentUser { UserId = null });

        await Assert.ThrowsAsync<UnauthorizedException>(() =>
            handler.Handle(new CreateProjectCommand("Project", null), CancellationToken.None));
    }
}
