using Dockyard.Tests.Shared;
namespace Dockyard.Dashboard.Tests;

// kind on a throwaway engine named by the environment, as in KindKubeconfigEngineTests.
[Trait("Kind", "Engine")]
[Trait("Component", "ClusterLifecycle")]
public sealed class ClusterLifecycleEngineTests
{
    const string Unmakeable = """
        kind: Cluster
        apiVersion: kind.x-k8s.io/v1alpha4
        networking:
          apiServerPort: 99999
        nodes:
        - role: control-plane
        """;

    [OptInFact(OptIn.Engine)]
    public async Task A_create_that_leaves_no_nodes_takes_its_definition_out_again()
    {
        if (Environment.GetEnvironmentVariable("DOCKYARD_TEST_KIND") is not { Length: > 0 } kind) { Assert.Skip("No kind named"); return; }
        var context = Environment.GetEnvironmentVariable("DOCKYARD_TEST_DOCKER_CONTEXT") is { Length: > 0 } c ? c : "default";
        var dir = Directory.CreateTempSubdirectory("dockyard-lifecycle-test-").FullName;
        var name = $"dockyard-e2e-{Guid.NewGuid():N}"[..24];
        var pushes = new List<IReadOnlyList<string>>();
        var lifecycle = new ClusterLifecycle(new KindActions(kind, context, new HostKubeconfig([Path.Combine(dir, "config")])), context,
            () => { pushes.Add(ClusterDefinitions.Names()); return Task.CompletedTask; }, _ => Task.FromResult(""));
        try
        {
            await Assert.ThrowsAnyAsync<Exception>(() => lifecycle.Create(name, new ClusterDefinition(Unmakeable, ClusterStorage.None, []), null, null));

            Assert.Null(ClusterDefinitions.Load(name));
            Assert.Contains(name, pushes[0]);
            Assert.DoesNotContain(name, pushes[^1]);
        }
        finally
        {
            ClusterDefinitions.Remove(name);
            Directory.Delete(dir, recursive: true);
        }
    }

    [OptInFact(OptIn.Engine)]
    public async Task A_remake_that_fails_keeps_the_definition_aside_where_the_agent_does_not_look()
    {
        if (Environment.GetEnvironmentVariable("DOCKYARD_TEST_KIND") is not { Length: > 0 } kind) { Assert.Skip("No kind named"); return; }
        var context = Environment.GetEnvironmentVariable("DOCKYARD_TEST_DOCKER_CONTEXT") is { Length: > 0 } c ? c : "default";
        var dir = Directory.CreateTempSubdirectory("dockyard-lifecycle-test-").FullName;
        var name = $"dockyard-e2e-{Guid.NewGuid():N}"[..24];
        var lifecycle = new ClusterLifecycle(new KindActions(kind, context, new HostKubeconfig([Path.Combine(dir, "config")])), context,
            () => Task.CompletedTask, _ => Task.FromResult(""));
        try
        {
            var e = await Assert.ThrowsAsync<InvalidOperationException>(() => lifecycle.Remake(name, new ClusterDefinition(Unmakeable, ClusterStorage.None, []), null, null));

            Assert.StartsWith($"{name} was deleted, and making it again failed", e.Message);
            Assert.Null(ClusterDefinitions.Load(name));
            Assert.Equal(Unmakeable, ClusterDefinitions.Load(name, ClusterLifecycle.LostFolder)?.Yaml);
        }
        finally
        {
            ClusterDefinitions.Remove(name);
            ClusterDefinitions.Remove(name, ClusterLifecycle.LostFolder);
            Directory.Delete(dir, recursive: true);
        }
    }
}
