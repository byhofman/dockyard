namespace Dockyard.Dashboard.Tests;

// The add-on choices, what one needs of another, and what follows an install, as Dockyard.Kind has them for the CLI and
// the dashboard alike.
[Trait("Kind", "Unit")]
[Trait("Component", "ClusterAddons")]
public sealed class AddonRuleTests
{
    [Fact]
    public void Each_choice_reads_as_the_dialogs_have_always_said_it()
    {
        Assert.Equal(
        [
            "CPU and memory use, for kubectl top and pod autoscaling: metrics-server 3.14.0",
            "Web apps by host name, through the load balancer: Traefik 43.0.0, an ingress controller",
            "HTTPS for its apps, trusted on this computer when trusted HTTPS is on: cert-manager v1.21.3, with the ClusterIssuer dockyard",
            "Metrics history for Headlamp's charts, light on memory: VictoriaMetrics 0.52.0",
            "A web UI for the cluster at dashboard.dev.dockyard.internal, with Traefik: Headlamp 0.46.0",
        ], ClusterAddons.All.Select(a => a.Choice("dev")));
        Assert.Equal("A web UI for the cluster at dashboard.<name>.dockyard.internal, with Traefik: Headlamp 0.46.0", Headlamp.Addon.Choice("<name>"));
    }

    [Fact]
    public void Headlamp_needs_Traefik_and_nothing_else_needs_anything()
    {
        Assert.Equal("Headlamp needs Traefik, so add traefik too", ClusterAddons.Problem([Headlamp.Addon]));
        Assert.Equal("Headlamp needs Traefik, so add traefik too", ClusterAddons.Problem([ClusterAddons.MetricsServer, CertManager.Addon, Headlamp.Addon]));
        Assert.Null(ClusterAddons.Problem([ClusterAddons.Traefik, Headlamp.Addon]));
        Assert.Null(ClusterAddons.Problem([]));
        Assert.Null(ClusterAddons.Problem(ClusterAddons.All.Where(a => a != Headlamp.Addon)));
        Assert.Equal([Headlamp.Addon], ClusterAddons.Dependents(ClusterAddons.Traefik));
        Assert.Empty(ClusterAddons.Dependents(Headlamp.Addon));
        Assert.Equal("Headlamp needs Traefik, so add traefik too", Assert.Throws<InvalidOperationException>(() => ClusterAddons.Require([Headlamp.Addon])).Message);
    }

    [Fact]
    public void What_an_addon_needs_is_one_of_the_addons_and_goes_in_before_it()
    {
        foreach (var (addon, i) in ClusterAddons.All.Select((a, i) => (a, i)))
            foreach (var release in addon.Requires)
                Assert.InRange(ClusterAddons.All.ToList().FindIndex(a => a.Release == release), 0, i - 1);
    }

    static string Unique() => $"dockyard-s12-{Guid.NewGuid():N}"[..24];

    // kind and helm are named but do not exist: the refusal has to come before either would run.
    [Fact]
    public async Task Kind_refuses_Headlamp_without_Traefik_before_it_runs_anything()
    {
        var dir = Directory.CreateTempSubdirectory("dockyard-addon-rule-").FullName;
        try
        {
            var actions = new KindActions(Path.Combine(dir, "no-kind"), "default", new HostKubeconfig([Path.Combine(dir, "config")]));
            var name = Unique();

            var create = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                actions.Create(name, new ClusterDefinition(KindCli.Config(0), ClusterStorage.None, ["headlamp"]), Path.Combine(dir, "no-helm"), null, null));
            var edit = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                actions.EditAddons(name, [ClusterAddons.Traefik, Headlamp.Addon], [Headlamp.Addon], NfsChange.Leave, Path.Combine(dir, "no-helm"), null, null));

            Assert.Equal("Headlamp needs Traefik, so add traefik too", create.Message);
            Assert.Equal("Headlamp needs Traefik, so add traefik too", edit.Message);
            Assert.False(File.Exists(Path.Combine(dir, "config")));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public async Task A_create_or_remake_with_Headlamp_alone_stops_before_the_definition_is_saved_or_anything_deleted()
    {
        var dir = Directory.CreateTempSubdirectory("dockyard-addon-rule-").FullName;
        var name = Unique();
        var pushes = 0;
        var lifecycle = new ClusterLifecycle(new KindActions(Path.Combine(dir, "no-kind"), "default", new HostKubeconfig([Path.Combine(dir, "config")])), "default",
            () => { pushes++; return Task.CompletedTask; }, _ => Task.FromResult(""));
        try
        {
            var headlampAlone = new ClusterDefinition(KindCli.Config(0), ClusterStorage.None, ["headlamp"]);

            await Assert.ThrowsAsync<InvalidOperationException>(() => lifecycle.Create(name, headlampAlone, Path.Combine(dir, "no-helm"), null));
            var remake = await Assert.ThrowsAsync<InvalidOperationException>(() => lifecycle.Remake(name, headlampAlone, Path.Combine(dir, "no-helm"), null));

            Assert.Equal("Headlamp needs Traefik, so add traefik too", remake.Message);
            Assert.Null(ClusterDefinitions.Load(name));
            Assert.Null(ClusterDefinitions.Load(name, ClusterLifecycle.LostFolder));
            Assert.Equal(0, pushes);
        }
        finally
        {
            if (ClusterDefinitions.Load(name) is not null) ClusterDefinitions.Remove(name);
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void A_new_cluster_and_an_edit_get_the_same_steps_after_the_same_charts()
    {
        IReadOnlyList<ClusterAddon> all = ClusterAddons.All;
        Assert.Equal([AddonFollowUp.MetricsAlias, AddonFollowUp.ClusterIssuer, AddonFollowUp.DomainIssuers, AddonFollowUp.HeadlampAddress],
            KindActions.FollowUps(all, all, hasClusterCa: true));
        Assert.Equal([AddonFollowUp.DomainIssuers], KindActions.FollowUps([CertManager.Addon], [CertManager.Addon], hasClusterCa: false));
        Assert.Empty(KindActions.FollowUps([ClusterAddons.MetricsServer, ClusterAddons.Traefik], [ClusterAddons.MetricsServer, ClusterAddons.Traefik], hasClusterCa: true));

        // cert-manager added to a cluster that has Headlamp: Headlamp's address is set again, now with https.
        Assert.Equal([AddonFollowUp.ClusterIssuer, AddonFollowUp.DomainIssuers, AddonFollowUp.HeadlampAddress],
            KindActions.FollowUps([CertManager.Addon], [ClusterAddons.Traefik, CertManager.Addon, Headlamp.Addon], hasClusterCa: true));
        // Headlamp kept while something else goes in: its address is left as it is.
        Assert.Empty(KindActions.FollowUps([ClusterAddons.MetricsServer], [ClusterAddons.MetricsServer, ClusterAddons.Traefik, Headlamp.Addon], hasClusterCa: true));
    }

    [Fact]
    public async Task A_step_after_an_install_that_fails_is_said_and_the_others_still_run()
    {
        var ran = new List<AddonFollowUp>();
        var lines = new List<string>();

        await KindActions.RunFollowUps(
            [AddonFollowUp.MetricsAlias, AddonFollowUp.ClusterIssuer, AddonFollowUp.DomainIssuers, AddonFollowUp.HeadlampAddress],
            step =>
            {
                ran.Add(step);
                return step switch
                {
                    AddonFollowUp.ClusterIssuer => throw new InvalidOperationException("no CA"),
                    AddonFollowUp.HeadlampAddress => throw new InvalidOperationException("Headlamp runs, but its address was not set up: refused"),
                    _ => Task.CompletedTask,
                };
            }, lines.Add);

        Assert.Equal([AddonFollowUp.MetricsAlias, AddonFollowUp.ClusterIssuer, AddonFollowUp.DomainIssuers, AddonFollowUp.HeadlampAddress], ran);
        Assert.Equal(["cert-manager runs, without the dockyard ClusterIssuer: no CA", "Headlamp runs, but its address was not set up: refused"], lines);
    }

    [Fact]
    public async Task A_step_s_bug_is_not_swallowed()
    {
        await Assert.ThrowsAsync<NullReferenceException>(() =>
            KindActions.RunFollowUps([AddonFollowUp.MetricsAlias], _ => throw new NullReferenceException(), null));
    }
}
