using Dockyard.Dashboard.Store;
using Dockyard.Tests.Shared;

namespace Dockyard.Dashboard.Tests;

// A real cluster on a throwaway engine named by the environment, made and changed through ClusterLifecycle as the CLI and
// the dashboard do. The kubeconfig is a temporary file and the agent is never told: the wants go nowhere.
[Trait("Kind", "Engine")]
[Trait("Component", "Clusters")]
[Trait("Component", "ClusterAddons")]
public sealed class AddonEditEngineTests
{
    [OptInFact(OptIn.Engine)]
    public async Task A_cluster_gets_its_addons_at_creation_and_an_edit_adds_Headlamp_with_Traefik_and_keeps_it_in_its_definition()
    {
        if (Environment.GetEnvironmentVariable("DOCKYARD_TEST_KIND") is not { Length: > 0 } kind) { Assert.Skip("No kind named"); return; }
        if (CliLocator.Locate("helm") is not { } helm) { Assert.Skip("No helm"); return; }
        var dockerContext = Environment.GetEnvironmentVariable("DOCKYARD_TEST_DOCKER_CONTEXT") is { Length: > 0 } c ? c : "default";
        var dir = Directory.CreateTempSubdirectory("dockyard-addon-edit-engine-test-").FullName;
        var name = $"dockyard-e2e-{Guid.NewGuid():N}"[..20];
        var lines = new List<string>();
        var pushes = 0;
        var lifecycle = new ClusterLifecycle(new KindActions(kind, dockerContext, new HostKubeconfig([Path.Combine(dir, "config")])), dockerContext,
            () => { pushes++; return Task.CompletedTask; }, _ => Task.FromResult(""));
        try
        {
            await lifecycle.Create(name, new ClusterDefinition(KindCli.Config(0), ClusterStorage.None, ["metrics-server"], LoadBalancer: false), helm, lines.Add);
            var created = ClusterDefinitions.Load(name)!;
            Assert.Equal(["metrics-server"], (await lifecycle.Current(name, created, helm)).Addons);

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                lifecycle.Change(name, created, [ClusterAddons.MetricsServer, Headlamp.Addon], ClusterStorage.None, helm, lines.Add));
            var remade = await lifecycle.Change(name, created, [ClusterAddons.MetricsServer, ClusterAddons.Traefik, Headlamp.Addon], ClusterStorage.None, helm, lines.Add);

            Assert.False(remade);
            Assert.Equal(["metrics-server", "traefik", "headlamp"], ClusterDefinitions.Load(name)!.Addons);
            var current = await lifecycle.Current(name, ClusterDefinitions.Load(name)!, helm);
            Assert.Equal(["metrics-server", "traefik", "headlamp"], current.Addons);
            Assert.Contains(lines, l => l.StartsWith($"Headlamp at http://{Headlamp.Host(name)}", StringComparison.Ordinal));
            Assert.True(pushes >= 2);
        }
        finally
        {
            // Through the lifecycle, so the load balancer proxy kind's cloud provider made for Traefik goes too.
            await lifecycle.Delete(name, null);
            ClusterDefinitions.Remove(name);
            Directory.Delete(dir, recursive: true);
        }
    }
}
