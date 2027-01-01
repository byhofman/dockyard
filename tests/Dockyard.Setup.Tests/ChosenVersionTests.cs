using Dockyard.Core;

namespace Dockyard.Setup.Tests;

// #472: the version a component is held at, for every component whose source has more than one.
[Trait("Kind", "Unit")]
[Trait("Component", "Updates")]
public sealed class ChosenVersionTests : IDisposable
{
    readonly TempSettings settings = new();
    readonly FakeHost host = new() { Installed = true, Newest = new Version(2, 0, 0) };

    public void Dispose() => settings.Dispose();

    static async Task<ComponentRow> Tray(DockyardSetup setup) => (await setup.ComponentsAsync(CancellationToken.None)).Single(r => r.Id == "Tray");

    [Fact]
    public async Task One_of_Dockyard_s_own_is_held_moved_there_and_then_left_alone()
    {
        var setup = Facade.For(host, settings);
        await setup.ComponentsAsync(CancellationToken.None);

        await setup.SetTargetVersion("tray", "0.9.0");
        host.NewestOf[Component.Tray] = new Version(0, 9, 0);
        var row = await Tray(setup);
        Assert.Equal(("0.9.0", "0.9.0", true), (row.Target, row.Newest, row.CanUpdate));

        host.NewestOf[Component.Tray] = new Version(1, 0, 0);
        await setup.SetTargetVersion("tray", "1.0.0");
        Assert.False((await Tray(setup)).CanUpdate);
        await setup.Update(["tray"], new ProgressLines());
        Assert.Empty(host.Calls);
    }

    [Fact]
    public async Task An_update_by_name_goes_to_the_version_chosen_since_the_last_check()
    {
        var setup = Facade.For(host, settings);
        await setup.ComponentsAsync(CancellationToken.None);
        host.NewestOf[Component.Tray] = new Version(1, 0, 0);

        await setup.SetTargetVersion("tray", "1.0.0");
        await setup.Update(["tray"], new ProgressLines());

        Assert.Empty(host.Calls);
    }

    [Fact]
    public async Task A_version_chosen_by_another_process_counts_at_once()
    {
        var dashboard = Facade.For(host, settings);
        await dashboard.ComponentsAsync(CancellationToken.None);
        var other = Settings.Load(settings.File);
        other.TargetVersions["Tray"] = "1.0.0";
        other.Save();
        host.NewestOf[Component.Tray] = new Version(1, 0, 0);

        await dashboard.Update(["tray"], new ProgressLines());
        Assert.Empty(host.Calls);
        Assert.Equal("1.0.0", (await Tray(dashboard)).Target);
    }

    [Theory]
    [InlineData("1.2")]
    [InlineData("v1.2.3")]
    [InlineData("1.2.3 --force")]
    public async Task Anything_but_a_version_is_refused(string text)
    {
        var setup = Facade.For(host, settings);
        await Assert.ThrowsAsync<ArgumentException>(() => setup.SetTargetVersion("tray", text));
        Assert.Null(setup.TargetVersion("tray"));
    }

    [Fact]
    public async Task A_release_that_is_not_there_and_a_source_with_one_version_are_refused_with_the_reason()
    {
        var setup = Facade.For(host, settings);
        host.NoSuchVersions.Add("9.9.9");
        Assert.Contains("There is no release 9.9.9", (await Assert.ThrowsAsync<InvalidOperationException>(() => setup.SetTargetVersion("tray", "9.9.9"))).Message);

        await setup.SetTargetVersion("tray", "0.9.0");
        host.NoVersion = "Homebrew installs only its newest version.";
        Assert.Contains(host.NoVersion, (await Assert.ThrowsAsync<InvalidOperationException>(() => setup.SetTargetVersion("tray", "0.8.0"))).Message);
        Assert.Equal(host.NoVersion, (await Tray(setup)).NoVersionBecause);

        await setup.SetTargetVersion("tray", "latest");
        Assert.Null(setup.TargetVersion("tray"));
    }
}
