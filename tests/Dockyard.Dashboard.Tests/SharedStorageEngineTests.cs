using Dockyard.Dashboard.Store;
using Dockyard.Tests.Shared;

namespace Dockyard.Dashboard.Tests;

// A real two-node cluster with shared storage on the engine the environment names, with a throwaway kubeconfig: a claim
// that pods on both nodes write to at once lands in one folder on the engine.
[Trait("Kind", "Engine")]
[Trait("Component", "ClusterStorage")]
public sealed class SharedStorageEngineTests
{
    [OptInFact(OptIn.Engine)]
    public async Task Pods_on_both_nodes_write_to_one_ReadWriteMany_claim_and_the_files_are_in_the_engines_folder()
    {
        if (Environment.GetEnvironmentVariable("DOCKYARD_TEST_KIND") is not { Length: > 0 } kind) { Assert.Skip("No kind named"); return; }
        var context = Environment.GetEnvironmentVariable("DOCKYARD_TEST_DOCKER_CONTEXT") is { Length: > 0 } c ? c : "default";
        var dir = Directory.CreateTempSubdirectory("dockyard-shared-engine-test-").FullName;
        var actions = new KindActions(kind, context, new HostKubeconfig([Path.Combine(dir, "config")]));
        const string name = "dockyard-shared-e2e";
        var controlPlane = name + "-control-plane";
        var ns = "dockyard-e2e-" + Guid.NewGuid().ToString("N")[..8];
        try
        {
            await actions.Create(name, new ClusterDefinition(KindCli.Config(1, sharedStorage: true), ClusterStorage.HostFolder, [], LoadBalancer: false), helm: null, clusterCa: null, onLine: null);
            var helper = SharedStorage.Images((await new ClusterShell(context, name).Kubectl(SharedStorage.ImagesQuery)).Output)!.Value.Helper;
            var manifest = string.Join("\n---\n",
                $"apiVersion: v1\nkind: Namespace\nmetadata:\n  name: {ns}",
                $"apiVersion: v1\nkind: PersistentVolumeClaim\nmetadata:\n  name: data\n  namespace: {ns}\nspec:\n  accessModes: [ReadWriteMany]\n  storageClassName: shared\n  resources:\n    requests:\n      storage: 1Gi",
                Pod("on-control-plane", controlPlane, ns, helper),
                Pod("on-worker", name + "-worker", ns, helper));
            var applied = await new ClusterShell(context, name).Apply(manifest);
            Assert.True(applied.ExitCode == 0, applied.Error);
            var wait = await new ClusterShell(context, name).Kubectl(
                "-n", ns, "wait", "--for=condition=Ready", "pod/on-control-plane", "pod/on-worker", "--timeout=180s");
            Assert.True(wait.ExitCode == 0, wait.Error);
            await Task.Delay(2000);
            var files = await DockerCommand.Run(["--context", context, "run", "--rm", "-v", SharedStorage.HostPath + ":/s", "alpine", "ls", $"/s/{ns}/data/files"]);
            Assert.Equal(["on-control-plane.txt", "on-worker.txt"], files.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Order());

            var volume = (await ClusterVolumes.Read(context, name)).Single(v => v.Namespace == ns && v.Claim == "data");
            Assert.Equal((VolumeProvider.SharedFolder, "Bound", $"{SharedStorage.HostPath}/{ns}/data/files"), (volume.Provider, volume.Status, volume.EnginePath));
        }
        finally
        {
            try { await actions.Delete(name); } catch (Exception) { }
            await DockerCommand.Run(["--context", context, "run", "--rm", "-v", SharedStorage.HostPath + ":/s", "alpine", "rm", "-rf", "/s/" + ns]);
            Directory.Delete(dir, recursive: true);
        }
    }

    static string Pod(string pod, string node, string ns, string image) =>
        $"apiVersion: v1\nkind: Pod\nmetadata:\n  name: {pod}\n  namespace: {ns}\nspec:\n  nodeName: {node}\n  tolerations: [{{operator: Exists}}]\n" +
        $"  containers:\n  - name: c\n    image: \"{image}\"\n    imagePullPolicy: IfNotPresent\n    command: [sh, -c, \"echo {pod} > /data/{pod}.txt; sleep 600\"]\n" +
        "    volumeMounts: [{name: d, mountPath: /data}]\n  volumes: [{name: d, persistentVolumeClaim: {claimName: data}}]";
}
