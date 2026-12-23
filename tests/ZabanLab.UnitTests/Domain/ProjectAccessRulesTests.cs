using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.UnitTests.Domain;

public sealed class ProjectAccessRulesTests
{
    private readonly Guid _ownerId = Guid.CreateVersion7();
    private readonly Guid _otherResearcherId = Guid.CreateVersion7();
    private readonly ResearchProject _project;

    public ProjectAccessRulesTests()
    {
        _project = ResearchProject.Create("Persian sentiment", null, _ownerId);
    }

    [Fact]
    public void Owner_CanViewEditAndDelete()
    {
        Assert.True(ProjectAccessRules.CanView(_project, _ownerId, false, false));
        Assert.True(ProjectAccessRules.CanEdit(_project, _ownerId, false));
        Assert.True(ProjectAccessRules.CanDelete(_project, _ownerId, false));
    }

    [Fact]
    public void OtherResearcher_CanDoNothing()
    {
        Assert.False(ProjectAccessRules.CanView(_project, _otherResearcherId, false, false));
        Assert.False(ProjectAccessRules.CanEdit(_project, _otherResearcherId, false));
        Assert.False(ProjectAccessRules.CanDelete(_project, _otherResearcherId, false));
    }

    [Fact]
    public void Reviewer_CanViewButNotChange()
    {
        Assert.True(ProjectAccessRules.CanView(_project, _otherResearcherId, false, true));
        Assert.False(ProjectAccessRules.CanEdit(_project, _otherResearcherId, false));
        Assert.False(ProjectAccessRules.CanDelete(_project, _otherResearcherId, false));
    }

    [Fact]
    public void Administrator_CanDoEverything()
    {
        Assert.True(ProjectAccessRules.CanView(_project, _otherResearcherId, true, false));
        Assert.True(ProjectAccessRules.CanEdit(_project, _otherResearcherId, true));
        Assert.True(ProjectAccessRules.CanDelete(_project, _otherResearcherId, true));
    }
}
