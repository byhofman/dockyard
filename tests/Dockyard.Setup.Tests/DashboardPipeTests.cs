using Dockyard.Shared;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Pipes")]
public sealed class DashboardPipeTests
{
    [Fact]
    public void Commands_stay_as_they_are_on_the_wire_and_parse_back()
    {
        Assert.Equal("show", new DashboardCommand.Show().ToWire());
        Assert.Equal("show tools", new DashboardCommand.Show(SectionId.Tools).ToWire());
        Assert.Equal("show settings", new DashboardCommand.Show(SectionId.Settings).ToWire());
        Assert.Equal("show containers", new DashboardCommand.Show(SectionId.Containers).ToWire());
        Assert.Equal("quit", new DashboardCommand.Quit().ToWire());
        Assert.All(Enum.GetValues<SectionId>(), s => Assert.Equal(new DashboardCommand.Show(s), DashboardCommand.Parse(new DashboardCommand.Show(s).ToWire())));
        Assert.Equal(new DashboardCommand.Quit(), DashboardCommand.Parse("quit"));
    }

    [Fact]
    public void A_section_is_matched_by_its_id_in_any_case_and_an_unknown_one_only_shows_the_window()
    {
        Assert.Equal(new DashboardCommand.Show(SectionId.Registries), DashboardCommand.Parse("show Registries"));
        Assert.Equal(new DashboardCommand.Show(), DashboardCommand.Parse("show Settings…"));
        Assert.Null(DashboardCommand.Parse("open tools"));
        Assert.Equal(["--section", "disk"], DashboardPipe.Arguments(SectionId.Disk));
        Assert.Empty(DashboardPipe.Arguments(null));
    }
}
