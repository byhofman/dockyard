namespace Dockyard.Kind;

// One NFS server for every cluster that asks for it, dockyard-nfs, which the engine's agent keeps running, and in each such
// cluster the NFS CSI driver with the storage class "nfs". A claim's folder is its namespace and name, so clusters share
// files the way the host folder does, but over NFS, as most real clusters do.
static class NfsStorage
{
    public const string ContainerName = Engine.KindNfsServer.ContainerName;
    public const string ClassName = "nfs";
    // The dockyard-nfs volume, which the server exports as its root, in the engine's own Docker.
    public const string EngineFolder = "/var/lib/docker/volumes/" + Engine.KindNfsServer.VolumeName + "/_data";

    public static readonly ClusterAddon Driver = new("the NFS CSI driver", "csi-driver-nfs", "csi-driver-nfs",
        "https://raw.githubusercontent.com/kubernetes-csi/csi-driver-nfs/master/charts", "v4.10.0", "kube-system", []);

    public static string StorageClass => $$"""
        apiVersion: storage.k8s.io/v1
        kind: StorageClass
        metadata:
          name: {{ClassName}}
          annotations:
            storageclass.kubernetes.io/is-default-class: "true"
        provisioner: nfs.csi.k8s.io
        parameters:
          server: {{ContainerName}}
          share: /
          subDir: ${pvc.metadata.namespace}/${pvc.metadata.name}
        reclaimPolicy: Retain
        volumeBindingMode: Immediate
        mountOptions:
        - nfsvers=4.2
        """;

    public static async Task Install(ClusterShell cluster, string kubeconfig, string? helm, string scratch, Action<string>? onLine)
    {
        if (helm is null) throw new InvalidOperationException("The cluster runs, but NFS storage goes in with Helm, which is not installed.");
        await ClusterAddons.Install(helm, Driver, kubeconfig, cluster.Name, scratch, onLine);
        onLine?.Invoke("Adding the nfs storage class");
        var (exit, output, error) = await cluster.Apply(StorageClass);
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) onLine?.Invoke(line);
        if (exit != 0) throw new InvalidOperationException($"Could not add the nfs storage class to {cluster.Name}: {error.Trim()}");
        await SharedStorage.KindDefault(cluster, isDefault: false);
    }

    // A change to NFS adds it and any other change removes it; one to or from the host folder needs the cluster made again.
    public static NfsChange Change(ClusterStorage from, ClusterStorage to)
    {
        if (from == to) return NfsChange.Leave;
        return to == ClusterStorage.Nfs ? NfsChange.Add : NfsChange.Remove;
    }

    // Claims on the class stay, and the dockyard-nfs server keeps the files.
    public static async Task Remove(ClusterShell cluster, string kubeconfig, string helm, Action<string>? onLine)
    {
        await ClusterAddons.Uninstall(helm, Driver, kubeconfig, cluster.Name, onLine);
        var (exit, _, error) = await cluster.Kubectl("delete", "storageclass", ClassName, "--ignore-not-found");
        if (exit != 0) throw new InvalidOperationException($"Could not remove the nfs storage class from {cluster.Name}: {error.Trim()}");
        await SharedStorage.KindDefault(cluster, isDefault: true);
    }
}
