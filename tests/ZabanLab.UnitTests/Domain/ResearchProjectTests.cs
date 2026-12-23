using ZabanLab.Domain.Common;
using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.UnitTests.Domain;

public sealed class ResearchProjectTests
{
    [Fact]
    public void Create_TrimsNameAndStartsAsDraft()
    {
        var ownerId = Guid.CreateVersion7();

        var project = ResearchProject.Create("  Persian hate speech  ", "  First study  ", ownerId);

        Assert.Equal("Persian hate speech", project.Name);
        Assert.Equal("First study", project.Description);
        Assert.Equal(ownerId, project.OwnerId);
        Assert.Equal(ProjectStatus.Draft, project.Status);
        Assert.NotEqual(Guid.Empty, project.Id);
    }

    [Fact]
    public void Create_WithoutName_Throws()
    {
        Assert.Throws<DomainValidationException>(() =>
            ResearchProject.Create("   ", null, Guid.CreateVersion7()));
    }

    [Fact]
    public void Create_WithTooLongName_Throws()
    {
        var name = new string('a', ResearchProject.NameMaxLength + 1);

        Assert.Throws<DomainValidationException>(() =>
            ResearchProject.Create(name, null, Guid.CreateVersion7()));
    }

    [Fact]
    public void Create_WithoutOwner_Throws()
    {
        Assert.Throws<DomainValidationException>(() =>
            ResearchProject.Create("Project", null, Guid.Empty));
    }

    [Fact]
    public void ArchivedProject_CannotBeRenamed()
    {
        var project = ResearchProject.Create("Project", null, Guid.CreateVersion7());
        project.Archive();

        Assert.Throws<DomainException>(() => project.Rename("New name"));
    }

    [Fact]
    public void Activate_SetsActiveStatus()
    {
        var project = ResearchProject.Create("Project", null, Guid.CreateVersion7());

        project.Activate();

        Assert.Equal(ProjectStatus.Active, project.Status);
    }
}
