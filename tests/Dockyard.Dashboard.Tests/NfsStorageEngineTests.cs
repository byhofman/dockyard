using Dockyard.Dashboard.Store;
using Dockyard.Tests.Shared;

namespace Dockyard.Dashboard.Tests;

// A real two-node cluster with NFS storage on the engine the environment names: pods on both nodes write to one claim
// of the class "nfs", and the files are in the dockyard-nfs volume, which the engine's agent runs from the definition.
[Trait("Kind", "Engine")]
[Trait("Component", "ClusterStorage")]
public sealed class NfsStorageEngineTests
{
    [OptInFact(OptIn.Engine)]
    public async Task Pods_on_both_nodes_write_to_one_nfs_claim_and_the_files_are_in_the_servers_volume()
    {
        if (Environment.GetEnvironmentVariable("DOCKYARD_TEST_KIND") is not { Length: > 0 } kind) { Assert.Skip("No kind named"); return; }
        if (Environment.GetEnvironmentVariable("DOCKYARD_TEST_HELM") is not { Length: > 0 } helm) { Assert.Skip("No helm named"); return; }
        var context = Environment.GetEnvironmentVariable("DOCKYARD_TEST_DOCKER_CONTEXT") is { Length: > 0 } c ? c : "default";
        var dir = Directory.CreateTempSubdirectory("dockyard-nfs-engine-test-").FullName;
        var actions = new KindActions(kind, context, new HostKubeconfig([Path.Combine(dir, "config")]));
        const string name = "dockyard-nfs-e2e";
        var controlPlane = name + "-control-plane";
        var ns = "dockyard-e2e-" + Guid.NewGuid().ToString("N")[..8];
        try
        {
            var definition = new ClusterDefinition(KindCli.Config(1), ClusterStorage.Nfs, []);
            ClusterDefinitions.Save(name, definition);
            await PushWants();
            await actions.Create(name, definition with { LoadBalancer = false }, helm, clusterCa: null, onLine: null);
            var helper = SharedStorage.Images((await new ClusterShell(context, name).Kubectl(SharedStorage.ImagesQuery)).Output)!.Value.Helper;
            var manifest = string.Join("\n---\n",
                $"apiVersion: v1\nkind: Namespace\nmetadata:\n  name: {ns}",
                $"apiVersion: v1\nkind: PersistentVolumeClaim\nmetadata:\n  name: data\n  namespace: {ns}\nspec:\n  accessModes: [ReadWriteMany]\n  storageClassName: {NfsStorage.ClassName}\n  resources:\n    requests:\n      storage: 1Gi",
                Pod("on-control-plane", controlPlane, ns, helper),
                Pod("on-worker", name + "-worker", ns, helper));
            var applied = await new ClusterShell(context, name).Apply(manifest);
            Assert.True(applied.ExitCode == 0, applied.Error);
            var wait = await new ClusterShell(context, name).Kubectl(
                "-n", ns, "wait", "--for=condition=Ready", "pod/on-control-plane", "pod/on-worker", "--timeout=300s");
            Assert.True(wait.ExitCode == 0, wait.Error + wait.Output);
            var files = (ExitCode: 1, Output: "", Error: "");
            for (var i = 0; i < 30 && files.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length < 2; i++)
            {
                await Task.Delay(1000);
                files = await DockerCommand.Run(["--context", context, "exec", NfsStorage.ContainerName, "ls", $"/export/{ns}/data"]);
            }
            Assert.Equal(["on-control-plane.txt", "on-worker.txt"], files.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Order());

            var volume = (await ClusterVolumes.Read(context, name)).Single(v => v.Namespace == ns && v.Claim == "data");
            Assert.Equal((VolumeProvider.Nfs, "Bound", $"{NfsStorage.ContainerName}:/{ns}/data"), (volume.Provider, volume.Status, volume.Where));
            var mountpoint = await DockerCommand.Run(["--context", context, "volume", "inspect", "-f", "{{.Mountpoint}}", Engine.KindNfsServer.VolumeName]);
            Assert.Equal($"{mountpoint.Output.Trim()}/{ns}/data", volume.EnginePath);
        }
        finally
        {
            try { await actions.Delete(name); } catch (Exception) { }
            await DockerCommand.Run(["--context", context, "exec", NfsStorage.ContainerName, "rm", "-rf", "/export/" + ns]);
            ClusterDefinitions.Remove(name);
            await PushWants();
            Directory.Delete(dir, recursive: true);
        }
    }

    static async Task PushWants()
    {
        using var setup = Dockyard.Setup.DockyardSetup.ForThisMachine();
        await setup.PushClusterWants();
    }

    static string Pod(string pod, string node, string ns, string image) =>
        $"apiVersion: v1\nkind: Pod\nmetadata:\n  name: {pod}\n  namespace: {ns}\nspec:\n  nodeName: {node}\n  tolerations: [{{operator: Exists}}]\n" +
        $"  containers:\n  - name: c\n    image: \"{image}\"\n    imagePullPolicy: IfNotPresent\n    command: [sh, -c, \"echo {pod} > /data/{pod}.txt; sleep 600\"]\n" +
        "    volumeMounts: [{name: d, mountPath: /data}]\n  volumes: [{name: d, persistentVolumeClaim: {claimName: data}}]";
}
