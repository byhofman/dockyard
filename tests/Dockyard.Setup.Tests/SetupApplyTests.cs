using Dockyard.Core;
using Dockyard.Hosts;

namespace Dockyard.Setup.Tests;

// What a setup run decides from its request, the host and settings.json, seen from outside the facade.
public sealed class SetupApplyTests : IDisposable
{
    readonly TempSettings settings = new();
    readonly ProgressLines progress = new();

    public void Dispose() => settings.Dispose();

    static IReadOnlyList<ComponentInfo> Catalog(bool desktop = true, bool composeByDefault = true) =>
    [
        new(Component.DockyardCli, "Dockyard CLI", Flag: "cli"),
        new(Component.Tray, "Dockyard tray", Flag: "tray", Default: desktop),
        new(Component.Dashboard, "Dashboard", Flag: "dashboard", Default: desktop),
        new(Component.Compose, "Docker Compose", Flag: "compose", Default: composeByDefault),
        new(Component.Buildx, "Docker Buildx", Flag: "buildx"),
        new(Component.LinuxEngine, "Linux engine", Flag: "linux-engine", IsEngine: true),
        new(Component.Engine, "Windows engine", Flag: "windows-engine", IsEngine: true),
    ];

    static SetupRequest Request(string[]? with = null, string[]? without = null, bool headless = false, bool start = false) =>
        new(with ?? [], without ?? [], null, false, false, Silent: true, Resume: false) { Start = start, Headless = headless };

    Task<int> Run(FakeHost host, SetupRequest request) => Facade.For(host, settings).Setup(request, progress, CancellationToken.None);

    IReadOnlyList<string> Errors => [.. progress.All.Where(p => p.Kind == SetupProgressKind.Error).Select(p => p.Line)];
    IReadOnlyList<string> Plan => progress.All.First(p => p.Plan is not null).Plan!;

    [Fact]
    public async Task A_flag_both_wanted_and_not_wanted_is_refused_and_nothing_runs()
    {
        var host = new FakeHost { Components = Catalog() };

        Assert.Equal(DockyardSetup.WrongArguments, await Run(host, Request(["compose"], ["compose"])));

        Assert.Equal(["compose is both wanted and not wanted"], Errors);
        Assert.Empty(host.Calls);
    }

    [Fact]
    public async Task A_component_s_name_works_as_its_flag()
    {
        var host = new FakeHost { Components = Catalog() };

        Assert.Equal(DockyardSetup.Ok, await Run(host, Request(without: ["Compose"])));

        Assert.Contains("Compose", Settings.Load(settings.File).RemovedComponents);
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, false, false)]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    public async Task A_rerun_keeps_the_dashboard_as_it_is_headless_or_not(bool has, bool headless, bool kept)
    {
        var host = new FakeHost { Installed = true, Dashboard = has, Components = Catalog() };

        await Run(host, Request(headless: headless));

        Assert.Equal(kept, host.Requests.Single().Dashboard);
    }

    [Fact]
    public async Task A_new_install_leaves_out_what_is_not_there_by_default_unless_asked()
    {
        var host = new FakeHost { Components = Catalog(composeByDefault: false) };
        await Run(host, Request());
        Assert.Equal(["Compose"], Settings.Load(settings.File).RemovedComponents);
        Assert.Contains(Component.Compose, host.Requests.Single().Without);

        settings.Settings.RemovedComponents = [];
        settings.Settings.Save();
        var asked = new FakeHost { Components = Catalog(composeByDefault: false) };
        await Run(asked, Request(["compose"]));
        Assert.Empty(Settings.Load(settings.File).RemovedComponents);
    }

    [Fact]
    public async Task The_dashboard_is_never_recorded_as_removed_whatever_the_request()
    {
        var host = new FakeHost { Components = Catalog(desktop: false) };

        await Run(host, Request(without: ["dashboard"]));

        Assert.Equal(["Tray"], Settings.Load(settings.File).RemovedComponents);
        Assert.False(host.Requests.Single().Dashboard);
    }

    [Fact]
    public async Task A_rerun_leaves_out_nothing_by_itself()
    {
        var host = new FakeHost { Installed = true, Dashboard = true, Components = Catalog(desktop: false, composeByDefault: false) };

        await Run(host, Request(headless: true));

        Assert.Empty(Settings.Load(settings.File).RemovedComponents);
        Assert.True(host.Requests.Single().Tray);
    }

    [Fact]
    public async Task Removed_names_this_system_does_not_know_are_kept_in_order()
    {
        settings.Settings.RemovedComponents = ["WindowsOnly"];
        settings.Settings.Save();
        var host = new FakeHost { Installed = true, Dashboard = true, Components = Catalog() };

        await Run(host, Request(without: ["compose", "buildx"]));

        Assert.Equal(["Buildx", "Compose", "WindowsOnly"], Settings.Load(settings.File).RemovedComponents);
    }

    [Fact]
    public async Task A_rerun_adds_what_was_removed_or_is_missing_and_removes_only_what_is_there()
    {
        settings.Settings.RemovedComponents = ["Buildx"];
        settings.Settings.Save();
        var host = new FakeHost { Installed = true, Dashboard = true, Components = Catalog() };
        host.Missing.UnionWith([Component.LinuxEngine, Component.Compose]);

        await Run(host, Request(["buildx", "compose"], ["linux-engine", "tray"], start: true));

        Assert.Equal(["Installing Dockyard", "Adding Docker Buildx", "Adding Docker Compose", "Starting up"], Plan);
        Assert.Equal(["install dashboard=True silent=True", "add Buildx", "add Compose", "start"], host.Calls);
    }

    [Fact]
    public async Task The_tray_and_the_dashboard_go_with_the_install_and_are_no_step_of_their_own()
    {
        var host = new FakeHost { Installed = true, Dashboard = true, Components = Catalog() };
        host.Missing.Add(Component.Tray);

        await Run(host, Request(["tray"], ["dashboard"]));

        Assert.Equal(["Installing Dockyard"], Plan);
        Assert.True(host.Requests.Single().Tray);
        Assert.False(host.Requests.Single().Dashboard);
    }

    [Fact]
    public async Task A_new_install_adds_and_removes_nothing_after_the_install()
    {
        var host = new FakeHost { Components = Catalog() };

        await Run(host, Request(["buildx"], ["compose"]));

        Assert.Equal(["Installing Dockyard"], Plan);
        Assert.Equal(["install dashboard=True silent=True"], host.Calls);
    }

    [Fact]
    public async Task The_request_s_source_and_kubectl_shell_are_saved_before_the_host_installs()
    {
        var host = new FakeHost { Components = Catalog() };

        await Run(host, new SetupRequest([], [], ToolSource.Dockyard, false, KubectlShell: true, Silent: true, Resume: false) { Start = false });

        var saved = Settings.Load(settings.File);
        Assert.Equal(ToolSource.Dockyard, saved.Source);
        Assert.True(saved.KubectlShell);
    }

    [Fact]
    public async Task A_reboot_is_the_outcome_and_nothing_starts()
    {
        var host = new FakeHost { Components = Catalog(), RebootNeeded = true };

        Assert.Equal(DockyardSetup.RebootRequired, await Run(host, Request(start: true)));

        Assert.DoesNotContain("start", host.Calls);
    }

    [Fact]
    public async Task A_dashboard_the_host_did_not_put_in_place_fails_the_run()
    {
        var host = new FakeHost { Components = Catalog(), IgnoresDashboard = true };

        Assert.Equal(DockyardSetup.Failed, await Run(host, Request()));

        Assert.Equal(["The dashboard was not installed"], Errors);
    }

    [Fact]
    public async Task A_dashboard_the_host_did_not_take_away_fails_the_run()
    {
        var host = new FakeHost { Installed = true, Dashboard = true, Components = Catalog(), IgnoresDashboard = true };

        Assert.Equal(DockyardSetup.Failed, await Run(host, Request(without: ["dashboard"])));

        Assert.Equal(["The dashboard was not removed"], Errors);
    }
}
