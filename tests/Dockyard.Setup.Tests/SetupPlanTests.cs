using Dockyard.Core;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Setup")]
public sealed class SetupPlanTests
{
    static readonly ComponentInfo Tray = new(Component.Tray, "Dockyard tray", Flag: "tray");
    static readonly ComponentInfo Dashboard = new(Component.Dashboard, "Dashboard", Flag: "dashboard", Default: false);
    static readonly ComponentInfo Compose = new(Component.Compose, "Docker Compose", Flag: "compose", Default: false);
    static readonly ComponentInfo Buildx = new(Component.Buildx, "Docker Buildx", Flag: "buildx");
    static readonly ComponentInfo Cli = new(Component.DockyardCli, "Dockyard CLI");
    static readonly IReadOnlyList<ComponentInfo> Catalog = [Cli, Tray, Dashboard, Compose, Buildx];

    [Theory]
    [InlineData("dashboard", null, false, false, true)]
    [InlineData(null, "dashboard", false, true, false)]
    [InlineData(null, null, true, false, false)]
    [InlineData(null, null, true, true, null)]
    [InlineData(null, null, false, false, null)]
    public void The_dashboard_is_asked_for_by_flag_and_declined_by_a_headless_new_install(string? with, string? without, bool headless, bool installed, bool? asked) =>
        Assert.Equal(asked, SetupPlan.DashboardAsked(with is null ? [] : [with], without is null ? [] : [without], headless, installed));

    [Fact]
    public void A_new_install_leaves_out_what_is_off_by_default_and_a_headless_one_the_tray_unless_named()
    {
        Assert.True(SetupPlan.LeftOutOfNewInstall(Compose, [], headless: false));
        Assert.False(SetupPlan.LeftOutOfNewInstall(Compose, ["compose"], headless: false));
        Assert.False(SetupPlan.LeftOutOfNewInstall(Buildx, [], headless: true));
        Assert.False(SetupPlan.LeftOutOfNewInstall(Tray, [], headless: false));
        Assert.True(SetupPlan.LeftOutOfNewInstall(Tray, [], headless: true));
        Assert.False(SetupPlan.LeftOutOfNewInstall(Tray, ["tray"], headless: true));
        Assert.False(SetupPlan.LeftOutOfNewInstall(Dashboard, [], headless: true));
        Assert.False(SetupPlan.LeftOutOfNewInstall(Cli, [], headless: true));
    }

    [Fact]
    public void A_plan_for_a_new_install_names_what_it_leaves_out_and_changes_nothing_after()
    {
        var plan = SetupPlan.For(Catalog, ["Buildx"], [], headless: true, installed: false, hasDashboard: false, removedBefore: []);

        Assert.Empty(plan.Problems);
        Assert.False(plan.Dashboard);
        Assert.Equal([Component.Tray, Component.Compose], plan.Removed);
        Assert.Empty(plan.Adds);
        Assert.Empty(plan.Removes);
    }

    [Fact]
    public void A_plan_for_a_rerun_names_what_the_request_changes_but_never_the_tray_or_the_dashboard()
    {
        var plan = SetupPlan.For(Catalog, ["compose", "tray"], ["buildx", "dashboard"], headless: false, installed: true, hasDashboard: true, removedBefore: [Component.Compose]);

        Assert.Empty(plan.Problems);
        Assert.False(plan.Dashboard);
        Assert.Equal([Component.Buildx], plan.Removed);
        Assert.Equal([Compose], plan.Adds);
        Assert.Equal([Buildx], plan.Removes);
    }

    [Fact]
    public void Conflicts_come_first_then_the_catalog_s_problems()
    {
        var plan = SetupPlan.For(Catalog, ["compose", "nothing"], ["compose"], headless: false, installed: true, hasDashboard: true, removedBefore: []);

        Assert.Equal(["compose is both wanted and not wanted", "nothing does not exist on this system"], plan.Problems);
    }

    [Fact]
    public void The_removed_setting_keeps_what_this_catalog_does_not_know()
    {
        Assert.Equal(["Buildx", "Compose", "Kind"], SetupPlan.RemovedSetting(Catalog, [Component.Compose, Component.Buildx], ["Kind", "Compose", "Tray"]));
    }

    [Fact]
    public async Task What_was_removed_before_is_added_even_where_something_answers_for_it()
    {
        var asked = new List<Component>();
        Task<SemVer?> Installed(Component c) { asked.Add(c); return Task.FromResult<SemVer?>(new SemVer(1, 0, 0)); }

        Assert.True(await SetupPlan.NeedsAdding(Compose, [Component.Compose], Installed));
        Assert.Empty(asked);
        Assert.False(await SetupPlan.NeedsAdding(Buildx, [Component.Compose], Installed));
        Assert.True(await SetupPlan.NeedsAdding(Buildx, [], _ => Task.FromResult<SemVer?>(null)));
        Assert.True(await SetupPlan.NeedsRemoving(Buildx, Installed));
        Assert.False(await SetupPlan.NeedsRemoving(Buildx, _ => Task.FromResult<SemVer?>(null)));
    }

    [Fact]
    public void The_steps_are_the_phases_then_the_adds_the_removes_and_starting_up()
    {
        Assert.Equal(["Dockyard", "Adding Docker Compose", "Removing Docker Buildx", "Starting up"], SetupPlan.Steps(["Dockyard"], [Compose], [Buildx], start: true));
        Assert.Equal(["Dockyard"], SetupPlan.Steps(["Dockyard"], [], [], start: false));
    }

    [Theory]
    [InlineData(false, false, false, false, "Setup finished, but Dockyard is not installed")]
    [InlineData(true, false, false, false, null)]
    [InlineData(false, true, false, true, "The dashboard was not installed")]
    [InlineData(false, true, true, false, "The dashboard was not removed")]
    [InlineData(false, true, true, true, null)]
    public void A_run_that_did_not_get_where_it_was_asked_to_says_so(bool reboot, bool installed, bool hasDashboard, bool dashboard, string? unfinished) =>
        Assert.Equal(unfinished, SetupPlan.Unfinished(reboot, installed, hasDashboard, dashboard));
}
