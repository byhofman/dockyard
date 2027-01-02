using Dockyard.Core;
using Dockyard.Kind;

namespace Dockyard.Setup.Tests;

// #461: which versions go together, and what an update, a chosen version and going back do about it.
[Trait("Kind", "Unit")]
[Trait("Component", "Updates")]
public sealed class VersionRulesTests : IDisposable
{
    readonly TempSettings settings = new();
    readonly FakeHost host = new()
    {
        Installed = true,
        Dashboard = true,
        Components =
        [
            new(Component.DockyardCli, "Dockyard"), new(Component.Tray, "Tray", Flag: "tray"), new(Component.Dashboard, "Dashboard", Flag: "dashboard"),
            new(Component.DockyardEngine, "Dockyard engine"), new(Component.Kind, "kind", Flag: "kind"), new(Component.Kubectl, "kubectl", Flag: "kubectl"),
        ],
    };

    public void Dispose() => settings.Dispose();

    static SemVer V(string text) => SemVer.Find(text)!;
    static VersionFacts Facts(params (Component Id, string Version)[] installed) => new(installed.ToDictionary(i => i.Id, i => V(i.Version)));

    DockyardSetup Setup(string apps = "1.0.0", string engine = "1.0.0")
    {
        foreach (var app in VersionRules.Apps) host.Versions[app] = V(apps);
        host.Versions[Component.DockyardEngine] = V(engine);
        host.Versions[Component.Kind] = V("0.20.0");
        host.Versions[Component.Kubectl] = V("1.36.0");
        foreach (var c in host.Components) Newest(c.Id, host.Versions[c.Id].ToString());
        return Facade.For(host, settings);
    }

    void Newest(Component id, string version) => host.NewestOf[id] = Version.Parse(version);
    void Cluster(string name, string version) => ClusterDefinitions.Save(name, new ClusterDefinition("kind: Cluster", ClusterStorage.None, [], KubernetesVersion: version), settings.ClusterFolder);
    static async Task<ComponentRow> Row(DockyardSetup setup, string id) => (await setup.ComponentsAsync(CancellationToken.None)).Single(r => r.Id == id);

    [Fact]
    public void Every_rule_is_broken_by_what_it_forbids_and_by_nothing_else()
    {
        Assert.Empty(VersionRules.Breaks(Facts((Component.DockyardCli, "1.2.0"), (Component.Tray, "1.2.9"), (Component.Dashboard, "0.0.0"))));
        Assert.Contains("same minor version", Assert.Single(VersionRules.Breaks(Facts((Component.DockyardCli, "1.2.0"), (Component.Tray, "1.3.0")))).Text);

        var clusters = Facts((Component.Kubectl, "1.36.1"), (Component.Kind, KindImages.KindVersion)) with { Clusters = [new("near", V("1.35.8")), new("also", V("1.37.0"))] };
        Assert.Empty(VersionRules.Breaks(clusters));
        Assert.Contains("far", Assert.Single(VersionRules.Breaks(clusters with { Clusters = [new("far", V("1.34.11"))] })).Text);
        Assert.Contains("brings no Kubernetes 1.36.0", Assert.Single(VersionRules.Breaks(clusters with { Clusters = [new("old", V("1.36.0"))] })).Text);
        // What another kind brings is not known, so nothing is said of it.
        Assert.Empty(VersionRules.Breaks(Facts((Component.Kind, "0.20.0")) with { Clusters = [new("old", V("1.36.0"))] }));

        var needs = new Dictionary<(Component, SemVer), IReadOnlyDictionary<Component, SemVer>> { [(Component.Tray, V("2.0.0"))] = new Dictionary<Component, SemVer> { [Component.DockyardEngine] = V("1.5.0") } };
        Assert.Single(VersionRules.Breaks(Facts((Component.Tray, "2.0.0"), (Component.DockyardEngine, "1.4.9")) with { Needs = needs }));
        Assert.Empty(VersionRules.Breaks(Facts((Component.Tray, "2.0.0"), (Component.DockyardEngine, "1.5.0")) with { Needs = needs }));
        Assert.Empty(VersionRules.Breaks(Facts((Component.Tray, "2.0.0")) with { Needs = needs }));
    }

    [Fact]
    public async Task Parts_that_only_fit_at_their_new_versions_are_offered_together_and_wait_together()
    {
        var setup = Setup();
        foreach (var app in VersionRules.Apps) Newest(app, "1.1.0");
        Assert.All(await setup.ComponentsAsync(CancellationToken.None), r => Assert.Equal(r.Group == "Dockyard" && r.Id != "DockyardEngine", r.CanUpdate));

        Newest(Component.Tray, "1.0.0");
        var cli = await Row(setup, "DockyardCli");
        Assert.False(cli.CanUpdate);
        Assert.Contains("same minor version", cli.HeldBack);
        Assert.Contains("Tray 1.0.0", cli.HeldBack);
    }

    [Fact]
    public async Task An_app_that_needs_a_newer_engine_waits_for_it_unless_that_one_goes_along()
    {
        var setup = Setup();
        foreach (var app in VersionRules.Apps)
        {
            Newest(app, "1.0.1");
            host.RequiresOf[app] = new() { ["engine"] = V("1.5.0") };
        }
        Assert.Contains("needs Dockyard engine 1.5.0 or newer", (await Row(setup, "Tray")).HeldBack);
        await Assert.ThrowsAsync<InvalidOperationException>(() => setup.Update(["tray"], new ProgressLines()));
        Assert.Empty(host.Calls);

        Newest(Component.DockyardEngine, "1.5.0");
        setup = Facade.For(host, settings);
        Assert.True((await Row(setup, "Tray")).CanUpdate);
        await setup.Update(["tray"], new ProgressLines());
        Assert.Equal(["update Tray,DockyardEngine"], host.Calls);
    }

    [Fact]
    public async Task Naming_one_app_moves_all_of_them_to_the_new_minor_version_and_a_patch_moves_alone()
    {
        var setup = Setup();
        foreach (var app in VersionRules.Apps) Newest(app, "1.0.1");
        await setup.Update(["tray"], new ProgressLines());
        Assert.Equal(["update Tray"], host.Calls);

        foreach (var app in VersionRules.Apps) Newest(app, "1.1.0");
        setup = Facade.For(host, settings);
        await setup.Update(["tray"], new ProgressLines());
        Assert.Equal(["DockyardCli", "Dashboard", "Tray"], host.Calls[^1]["update ".Length..].Split(',').OrderBy(id => id == "DockyardCli" ? 0 : id == "Dashboard" ? 1 : 2));
    }

    [Fact]
    public async Task Kubectl_stays_near_the_clusters_and_one_already_too_far_may_still_come_nearer()
    {
        Cluster("dev", "v1.35.8");
        var setup = Setup();
        Newest(Component.Kubectl, "1.37.2");
        Assert.Contains("cluster dev", (await Row(setup, "Kubectl")).HeldBack);

        host.Versions[Component.Kubectl] = V("1.32.0");
        Newest(Component.Kubectl, "1.33.0");
        Assert.True((await Row(Facade.For(host, settings), "Kubectl")).CanUpdate);
    }

    [Fact]
    public async Task A_counterpart_in_its_cooldown_gives_the_others_its_day()
    {
        settings.Settings.UpdateCooldownDays = 7;
        settings.Settings.Save();
        foreach (var app in new[] { Component.DockyardCli, Component.Dashboard })
            SeenReleases.ReadyOn(settings.Settings.Folder, ComponentIds.Name(app), V("1.1.0"), 7, DateTime.UtcNow.AddDays(-8));
        var setup = Setup();
        foreach (var app in VersionRules.Apps) Newest(app, "1.1.0");

        var rows = await setup.ComponentsAsync(CancellationToken.None);
        var tray = rows.Single(r => r.Id == "Tray").WaitsUntil;
        Assert.NotNull(tray);
        Assert.Equal((false, null, tray), rows.Where(r => r.Id == "DockyardCli").Select(r => (r.CanUpdate, r.HeldBack, r.WaitsUntil)).Single());
    }

    [Fact]
    public async Task Choosing_a_version_that_breaks_a_rule_is_warned_of_and_allowed()
    {
        var setup = Setup("1.1.0");
        Assert.Contains("Tray 1.0.0", Assert.Single(await setup.VersionWarnings("tray", "1.0.0")));
        Assert.Empty(await setup.VersionWarnings("tray", "1.1.5"));

        await setup.SetTargetVersion("tray", "1.0.0");
        Newest(Component.Tray, "1.0.0");
        await setup.Update(["tray"], new ProgressLines());
        Assert.Equal(["update Tray"], host.Calls);
    }

    [Fact]
    public async Task Going_back_takes_the_apps_back_together_and_holds_them_there()
    {
        var setup = Setup();
        foreach (var app in VersionRules.Apps) Newest(app, "1.1.0");
        await setup.Update(null, new ProgressLines());
        Assert.Equal("1.0.0", (await Row(setup, "Tray")).Previous);

        var plan = await setup.PlanRollBack("tray");
        Assert.Empty(plan.Warnings);
        Assert.Equal(["DockyardCli", "Dashboard", "Tray"], plan.Moves.Select(m => m.Id).OrderBy(id => id == "DockyardCli" ? 0 : id == "Dashboard" ? 1 : 2));
        foreach (var app in VersionRules.Apps) Newest(app, "1.0.0");
        await setup.RollBack(plan, new ProgressLines());

        Assert.All(VersionRules.Apps, app => Assert.Equal(V("1.0.0"), host.Versions[app]));
        Assert.Equal("1.0.0", setup.TargetVersion("dashboard"));
        Assert.Contains("already", (await Assert.ThrowsAsync<InvalidOperationException>(() => setup.PlanRollBack("tray"))).Message);
    }

    [Fact]
    public async Task What_moved_before_an_update_failed_can_go_back()
    {
        var setup = Setup();
        Newest(Component.Kind, "0.21.0");
        Newest(Component.Kubectl, "1.37.0");
        host.FailsAt = Component.Kubectl;

        await Assert.ThrowsAsync<InvalidOperationException>(() => setup.Update(["kind", "kubectl"], new ProgressLines()));

        Assert.Equal("0.20.0", (await Row(setup, "Kind")).Previous);
        Assert.Null((await Row(setup, "Kubectl")).Previous);
    }

    [Fact]
    public async Task Going_back_that_fails_holds_nothing_it_did_not_move()
    {
        var setup = Setup();
        Newest(Component.Kind, "0.21.0");
        await setup.Update(["kind"], new ProgressLines());
        var plan = await setup.PlanRollBack("kind");
        Newest(Component.Kind, "0.20.0");
        host.FailsAt = Component.Kind;

        await Assert.ThrowsAsync<InvalidOperationException>(() => setup.RollBack(plan, new ProgressLines()));

        Assert.Null(setup.TargetVersion("kind"));
        Assert.Equal(V("0.21.0"), host.Versions[Component.Kind]);
    }

    [Fact]
    public async Task Going_back_to_an_engine_older_than_the_apps_need_is_warned_of()
    {
        var setup = Setup();
        foreach (var app in VersionRules.Apps) host.RequiresOf[app] = new() { ["engine"] = V("1.0.0") };

        Assert.Contains("needs Dockyard engine 1.0.0 or newer", Assert.Single((await setup.VersionWarnings("DockyardEngine", "0.9.0")).Distinct(), w => w.Contains("Tray")));
    }

    [Fact]
    public async Task One_part_looked_at_alone_is_judged_with_the_others_and_named_twice_moves_once()
    {
        var setup = Setup();
        foreach (var app in VersionRules.Apps) Newest(app, "1.1.0");

        var check = Assert.Single(await setup.Check([Component.Tray], skipStoppedEngines: true, CancellationToken.None));
        Assert.True(check.Row.CanUpdate);

        Newest(Component.Kind, "0.21.0");
        await setup.Update(["kind", "kind"], new ProgressLines());
        Assert.Equal(["update Kind"], host.Calls);
    }

    [Fact]
    public async Task A_tool_updates_also_when_Dockyard_s_own_releases_cannot_be_looked_up()
    {
        var setup = Setup();
        Newest(Component.Kind, "0.21.0");
        await setup.ComponentsAsync(CancellationToken.None);
        host.LatestFailure = new HttpRequestException("github.com cannot be reached");
        await setup.Update(["kind"], new ProgressLines());
        Assert.Equal(["update Kind"], host.Calls);
    }

    [Fact]
    public void An_app_knows_what_its_own_release_needs_of_the_engine()
    {
        var bound = ComponentIndex.OwnRequirements(Component.Tray, V("99.0.0"))!["engine"];
        Assert.True(bound > ComponentIndex.Development);
        Assert.Equal(V($"{bound}-beta.1"), ComponentIndex.OwnRequirements(Component.Tray, V($"{bound}-beta.1"))!["engine"]);
        Assert.Null(ComponentIndex.OwnRequirements(Component.DockyardEngine, V("99.0.0")));
    }

    [Fact]
    public async Task Nothing_to_go_back_to_and_a_version_that_is_gone_change_nothing()
    {
        var setup = Setup();
        Assert.Contains("No earlier version", (await Assert.ThrowsAsync<InvalidOperationException>(() => setup.PlanRollBack("kind"))).Message);

        Newest(Component.Kind, "0.21.0");
        await setup.Update(["kind"], new ProgressLines());
        host.NoSuchVersions.Add("0.20.0");
        var plan = await setup.PlanRollBack("kind");
        await Assert.ThrowsAsync<InvalidOperationException>(() => setup.RollBack(plan, new ProgressLines()));
        Assert.Null(setup.TargetVersion("kind"));
        Assert.Single(host.Calls);
    }

    [Fact]
    public async Task An_update_that_changed_nothing_is_said_and_leaves_nothing_to_go_back_to()
    {
        var setup = Setup();
        Newest(Component.Kind, "0.21.0");
        host.StaysWhereItIs.Add(Component.Kind);
        var lines = new ProgressLines();

        await setup.Update(["kind"], lines);

        Assert.Contains(lines.All, l => l.Text.Contains("still at 0.20.0"));
        Assert.Null((await Row(setup, "Kind")).Previous);
    }

    [Fact]
    public void The_relations_name_components_and_parts_of_Dockyard()
    {
        Assert.Equal(["Docker Engine", "Compose"], ComponentRelations.UsersOf([new(Component.LinuxEngine, "Docker Engine"), new(Component.Compose, "Compose"), new(Component.DockerCli, "docker")], Component.DockerCli).Select(c => c.Title));
        Assert.Contains("clusters", ComponentRelations.FeaturesOn(Component.Kind));
        Assert.All(ClusterAddons.All, a => Assert.Contains(a.Title, string.Join(" ", ComponentRelations.FeaturesOn(Component.Helm))));
    }
}
