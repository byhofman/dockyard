using Dockyard.Core;
using Dockyard.Hosts;
using Xunit;

namespace Dockyard.Setup.Tests;

// #285: whether the dashboard is installed comes from its files, by one rule, in every view and every change.
[Trait("Kind", "Unit")]
[Trait("Component", "ComponentRules")]
public sealed class DashboardPresenceTests : IDisposable
{
    static readonly string Dashboard = ComponentIds.Name(Component.Dashboard);
    static readonly IReadOnlyList<ComponentInfo> Catalog =
    [
        new(Component.DockyardCli, "Dockyard CLI", Flag: "cli"),
        new(Component.Tray, "Dockyard tray", Flag: "tray"),
        new(Component.Dashboard, "Dashboard", Flag: "dashboard"),
        new(Component.Compose, "Docker Compose", Flag: "compose"),
    ];

    readonly TempSettings settings = new();
    readonly ProgressLines progress = new();

    public void Dispose() => settings.Dispose();

    DockyardSetup For(FakeHost host) => new(host, settings.Settings, ShellProfilesFor.Nothing) { Caller = null, Errors = settings.Errors, ClusterFolder = settings.ClusterFolder, DashboardOpen = () => false, Kubeconfig = settings.Kubeconfig };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Every_view_takes_the_dashboard_from_its_files_whatever_settings_json_says(bool files)
    {
        // settings.json says the opposite of the files.
        settings.Settings.RemovedComponents = files ? [Dashboard] : [];
        settings.Settings.Save();
        var host = new FakeHost { Installed = true, Dashboard = files, Components = Catalog };
        var setup = For(host);

        Assert.Equal(files, setup.IsPresent(Component.Dashboard));
        var row = setup.Components().Single(r => r.Id == Dashboard);
        Assert.Equal(files, row.Default);
        Assert.Equal(files, row.CanRemove);
        Assert.Equal(!files, row.CanAdd);
        var check = (await setup.CheckUpdates([Dashboard], CancellationToken.None)).Single().Row;
        Assert.Equal(files, check.Default);
        Assert.Equal(files, check.CanRemove);
    }

    [Fact]
    public async Task Removing_adding_or_leaving_out_the_dashboard_never_records_it_in_settings_json()
    {
        var host = new FakeHost { Installed = true, Dashboard = true, Components = Catalog };
        var setup = For(host);

        await setup.Remove("dashboard", removeData: false, progress);
        Assert.False(host.Dashboard);
        Assert.DoesNotContain(Dashboard, Settings.Load(settings.File).RemovedComponents);
        Assert.False(setup.IsPresent(Component.Dashboard));

        await setup.Add("dashboard", progress);
        Assert.True(host.Dashboard);
        Assert.True(setup.IsPresent(Component.Dashboard));

        Assert.Equal(DockyardSetup.Ok, await setup.Setup(new SetupRequest([], ["dashboard", "compose"], null, false, false, Silent: true, Resume: false) { Start = false }, progress, CancellationToken.None));
        Assert.False(host.Dashboard);
        Assert.Equal([ComponentIds.Name(Component.Compose)], Settings.Load(settings.File).RemovedComponents);
    }

    [Fact]
    public async Task A_new_install_without_the_dashboard_leaves_it_out_by_its_files_only()
    {
        var host = new FakeHost { Components = [.. Catalog.Select(c => c.Id == Component.Dashboard ? c with { Default = false } : c)] };
        var setup = For(host);

        Assert.Equal(DockyardSetup.Ok, await setup.Setup(new SetupRequest([], [], null, false, false, Silent: true, Resume: false) { Start = false }, progress, CancellationToken.None));

        Assert.False(host.Dashboard);
        Assert.DoesNotContain(Dashboard, Settings.Load(settings.File).RemovedComponents);
    }

    [Fact]
    public void The_rule_keeps_what_its_files_decide_out_of_the_removed_list()
    {
        Assert.True(ComponentRules.PresentByFiles(Component.Dashboard));
        Assert.All(Catalog.Where(c => c.Id != Component.Dashboard), c => Assert.False(ComponentRules.PresentByFiles(c.Id)));
        var removed = ComponentRules.Removed(Catalog, [Component.Dashboard, Component.Compose], [], ["dashboard", "tray"]);
        Assert.Equal([Component.Compose, Component.Tray], removed);
    }
}
