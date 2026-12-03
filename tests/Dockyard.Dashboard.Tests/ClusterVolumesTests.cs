namespace Dockyard.Dashboard.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Clusters")]
[Trait("Component", "ClusterStorage")]
public sealed class ClusterVolumesTests
{
    // kubectl get persistentvolumes,persistentvolumeclaims --all-namespaces -o json, cut down to what is read: one volume
    // from each provider, one made by hand that points out of the shared folder, a bound claim and a waiting one.
    internal const string Fixture = """
        {
          "apiVersion": "v1",
          "kind": "List",
          "items": [
            {
              "apiVersion": "v1", "kind": "PersistentVolume",
              "metadata": { "name": "pvc-5f1c2e0a-nfs", "annotations": { "pv.kubernetes.io/provisioned-by": "nfs.csi.k8s.io" } },
              "spec": {
                "accessModes": ["ReadWriteMany"], "capacity": { "storage": "2Gi" },
                "claimRef": { "kind": "PersistentVolumeClaim", "namespace": "shop", "name": "uploads" },
                "csi": {
                  "driver": "nfs.csi.k8s.io",
                  "volumeHandle": "dockyard-nfs##shop/uploads#pvc-5f1c2e0a-nfs#",
                  "volumeAttributes": { "csi.storage.k8s.io/pvc/name": "uploads", "csi.storage.k8s.io/pvc/namespace": "shop", "server": "dockyard-nfs", "share": "/", "subDir": "shop/uploads" }
                },
                "mountOptions": ["nfsvers=4.2"], "persistentVolumeReclaimPolicy": "Retain", "storageClassName": "nfs", "volumeMode": "Filesystem"
              },
              "status": { "phase": "Bound" }
            },
            {
              "apiVersion": "v1", "kind": "PersistentVolume",
              "metadata": { "name": "pvc-8a2d-shared" },
              "spec": {
                "accessModes": ["ReadWriteMany"], "capacity": { "storage": "1Gi" },
                "claimRef": { "namespace": "shop", "name": "cache" },
                "hostPath": { "path": "/var/dockyard-shared/shop/cache/files", "type": "DirectoryOrCreate" },
                "persistentVolumeReclaimPolicy": "Retain", "storageClassName": "shared"
              },
              "status": { "phase": "Bound" }
            },
            {
              "apiVersion": "v1", "kind": "PersistentVolume",
              "metadata": { "name": "pvc-77e0-standard" },
              "spec": {
                "accessModes": ["ReadWriteOnce"], "capacity": { "storage": "8Gi" },
                "claimRef": { "namespace": "default", "name": "db" },
                "hostPath": { "path": "/var/local-path-provisioner/pvc-77e0-standard_default_db", "type": "DirectoryOrCreate" },
                "nodeAffinity": { "required": { "nodeSelectorTerms": [ { "matchExpressions": [ { "key": "kubernetes.io/hostname", "operator": "In", "values": ["dev-worker"] } ] } ] } },
                "persistentVolumeReclaimPolicy": "Delete", "storageClassName": "standard"
              },
              "status": { "phase": "Released" }
            },
            {
              "apiVersion": "v1", "kind": "PersistentVolume",
              "metadata": { "name": "by-hand" },
              "spec": { "accessModes": ["ReadOnlyMany"], "capacity": { "storage": "1Mi" }, "hostPath": { "path": "/var/dockyard-shared/../../etc" } },
              "status": { "phase": "Available" }
            },
            {
              "apiVersion": "v1", "kind": "PersistentVolumeClaim",
              "metadata": { "name": "uploads", "namespace": "shop" },
              "spec": { "accessModes": ["ReadWriteMany"], "resources": { "requests": { "storage": "2Gi" } }, "storageClassName": "nfs", "volumeName": "pvc-5f1c2e0a-nfs" },
              "status": { "phase": "Bound" }
            },
            {
              "apiVersion": "v1", "kind": "PersistentVolumeClaim",
              "metadata": { "name": "logs", "namespace": "shop" },
              "spec": { "accessModes": ["ReadWriteOnce"], "resources": { "requests": { "storage": "500Mi" } }, "storageClassName": "standard" },
              "status": { "phase": "Pending" }
            }
          ]
        }
        """;

    static ClusterVolume Find(IReadOnlyList<ClusterVolume> volumes, string? name, string? claim = null) =>
        volumes.Single(v => v.Name == name && (claim is null || v.Claim == claim));

    [Fact]
    public void Each_volume_has_its_claim_class_size_and_status_and_the_waiting_claims_come_after()
    {
        var volumes = ClusterVolumes.Parse(Fixture);

        Assert.Equal(["default/db", "shop/cache", "shop/logs", "shop/uploads", "-"], volumes.Select(v => v.ClaimText));
        var nfs = Find(volumes, "pvc-5f1c2e0a-nfs");
        Assert.Equal(("nfs", "2Gi", "RWX", "Bound"), (nfs.StorageClass, nfs.Size, nfs.AccessText, nfs.Status));
        var released = Find(volumes, "pvc-77e0-standard");
        Assert.Equal(("standard", "Released", "RWO"), (released.StorageClass, released.Status, released.AccessText));

        var waiting = Find(volumes, null, "logs");
        Assert.Equal(("shop", "standard", "500Mi", "Pending", "Not provisioned yet"), (waiting.Namespace, waiting.StorageClass, waiting.Size, waiting.Status, waiting.Where));
        Assert.Null(waiting.EnginePath);
        Assert.DoesNotContain(volumes, v => v.Name is null && v.Claim == "uploads");
    }

    [Fact]
    public void Where_the_files_are_follows_the_provider()
    {
        var volumes = ClusterVolumes.Parse(Fixture);

        var nfs = Find(volumes, "pvc-5f1c2e0a-nfs");
        Assert.Equal(VolumeProvider.Nfs, nfs.Provider);
        Assert.Equal("dockyard-nfs:/shop/uploads", nfs.Where);
        Assert.Equal("/var/lib/docker/volumes/dockyard-nfs/_data/shop/uploads", nfs.EnginePath);

        var shared = Find(volumes, "pvc-8a2d-shared");
        Assert.Equal(VolumeProvider.SharedFolder, shared.Provider);
        Assert.Equal("/var/lib/dockyard/shared/shop/cache/files", shared.EnginePath);

        var local = Find(volumes, "pvc-77e0-standard");
        Assert.Equal(VolumeProvider.NodeLocal, local.Provider);
        Assert.Equal("/var/local-path-provisioner/pvc-77e0-standard_default_db on node dev-worker", local.Where);
        Assert.Null(local.EnginePath);
    }

    [Fact]
    public void This_computer_opens_only_folders_it_reaches_and_never_one_that_climbs_out()
    {
        var volumes = ClusterVolumes.Parse(Fixture);
        var nfs = Find(volumes, "pvc-5f1c2e0a-nfs");
        var shared = Find(volumes, "pvc-8a2d-shared");

        Assert.Equal(@"\\wsl.localhost\dockyard\var\lib\docker\volumes\dockyard-nfs\_data\shop\uploads", ClusterVolumes.HostFolder(nfs, wslEngine: true, linuxHost: false));
        Assert.Equal(@"\\wsl.localhost\dockyard\var\lib\dockyard\shared\shop\cache\files", ClusterVolumes.HostFolder(shared, wslEngine: true, linuxHost: false));
        Assert.Equal("/var/lib/dockyard/shared/shop/cache/files", ClusterVolumes.HostFolder(shared, wslEngine: false, linuxHost: true));
        Assert.Null(ClusterVolumes.HostFolder(nfs, wslEngine: false, linuxHost: true));
        Assert.Null(ClusterVolumes.HostFolder(shared, wslEngine: false, linuxHost: false));
        Assert.Null(ClusterVolumes.HostFolder(Find(volumes, "pvc-77e0-standard"), wslEngine: true, linuxHost: true));

        var byHand = Find(volumes, "by-hand");
        Assert.Equal(VolumeProvider.SharedFolder, byHand.Provider);
        Assert.Null(ClusterVolumes.HostFolder(byHand, wslEngine: true, linuxHost: true));
    }

    [Fact]
    public void An_nfs_volume_on_another_server_has_no_folder_on_the_engine()
    {
        var json = """
            {"kind":"PersistentVolume","metadata":{"name":"far"},"spec":{"nfs":{"server":"10.0.0.5","path":"/exports/team"},"capacity":{"storage":"5Gi"}},"status":{"phase":"Available"}}
            """;
        var far = Assert.Single(ClusterVolumes.Parse(json));
        Assert.Equal(("10.0.0.5:/exports/team", null, "-"), (far.Where, far.EnginePath, far.ClaimText));
    }

    [Fact]
    public void A_cluster_without_volumes_reads_as_none()
    {
        Assert.Empty(ClusterVolumes.Parse("""{"apiVersion":"v1","items":[],"kind":"List","metadata":{"resourceVersion":""}}"""));
        Assert.Empty(ClusterVolumes.Parse(""));
    }

    [Fact]
    public void Kubectl_runs_in_the_control_plane_as_its_admin()
    {
        Assert.Equal(["--context", "linux", "exec", "dev-control-plane", "kubectl", "--kubeconfig", "/etc/kubernetes/admin.conf", "get", "pv"],
            new ClusterShell("linux", "dev").KubectlArgs("get", "pv"));
        Assert.Equal("default", new ClusterShell("", "dev").KubectlArgs()[1]);
    }
}
