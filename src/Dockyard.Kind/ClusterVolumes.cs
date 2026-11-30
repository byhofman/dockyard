using System.Text.Json;
using System.Text.RegularExpressions;

namespace Dockyard.Kind;

enum VolumeProvider { Nfs, SharedFolder, NodeLocal, Other }

// A persistent volume and its claim, or a claim that has no volume yet (Name is null then). Where says where its files
// are as the cluster sees them; EnginePath is the folder on the engine's Linux when they are on it.
sealed record ClusterVolume(
    string? Name, string? Namespace, string? Claim, string? StorageClass, string? Size, IReadOnlyList<string> AccessModes,
    string Status, VolumeProvider Provider, string Where, string? EnginePath)
{
    public string ClaimText => Claim is null ? "-" : $"{Namespace}/{Claim}";
    public string AccessText => AccessModes.Count == 0 ? "-" : string.Join(", ", AccessModes.Select(Short));
    public string Summary => string.Join("  ·  ", new[] { StorageClass ?? "no class", Size, AccessText, Name }.OfType<string>());
    public bool IsBound => Status == "Bound";

    static string Short(string mode) => mode switch
    {
        "ReadWriteOnce" => "RWO",
        "ReadWriteMany" => "RWX",
        "ReadOnlyMany" => "ROX",
        "ReadWriteOncePod" => "RWOP",
        _ => mode,
    };
}

// What a cluster's storage provisioned: every persistent volume with its claim, and the claims still waiting for one.
static partial class ClusterVolumes
{
    public static async Task<IReadOnlyList<ClusterVolume>> Read(string dockerContext, string cluster) =>
        Parse(await new ClusterKubectl(dockerContext, cluster).Get("persistentvolumes,persistentvolumeclaims"));

    public static IReadOnlyList<ClusterVolume> Parse(string json)
    {
        using var document = JsonDocument.Parse(json.Length > 0 ? json : "{}");
        var items = ClusterKubectl.Items(document);
        var volumes = items.Where(i => ClusterKubectl.Text(i, "kind") == "PersistentVolume").Select(Volume).ToList();
        var waiting = items.Where(i => ClusterKubectl.Text(i, "kind") == "PersistentVolumeClaim" && ClusterKubectl.Text(i, "status", "phase") != "Bound")
            .Select(WaitingClaim);
        return [.. volumes.Concat(waiting).OrderBy(v => v.Claim is null).ThenBy(v => v.Namespace).ThenBy(v => v.Claim).ThenBy(v => v.Name)];
    }

    static ClusterVolume Volume(JsonElement pv)
    {
        var spec = ClusterKubectl.At(pv, "spec") ?? default;
        var (provider, where, enginePath) = Location(spec);
        return new(
            ClusterKubectl.Text(pv, "metadata", "name"),
            ClusterKubectl.Text(spec, "claimRef", "namespace"),
            ClusterKubectl.Text(spec, "claimRef", "name"),
            ClusterKubectl.Text(spec, "storageClassName") is { Length: > 0 } c ? c : null,
            ClusterKubectl.Text(spec, "capacity", "storage"),
            Strings(ClusterKubectl.At(spec, "accessModes")),
            ClusterKubectl.Text(pv, "status", "phase") ?? "Unknown",
            provider, where, enginePath);
    }

    static ClusterVolume WaitingClaim(JsonElement pvc)
    {
        var spec = ClusterKubectl.At(pvc, "spec") ?? default;
        return new(
            null,
            ClusterKubectl.Text(pvc, "metadata", "namespace"),
            ClusterKubectl.Text(pvc, "metadata", "name"),
            ClusterKubectl.Text(spec, "storageClassName") is { Length: > 0 } c ? c : null,
            ClusterKubectl.Text(spec, "resources", "requests", "storage"),
            Strings(ClusterKubectl.At(spec, "accessModes")),
            ClusterKubectl.Text(pvc, "status", "phase") ?? "Pending",
            VolumeProvider.Other, "Not provisioned yet", null);
    }

    static (VolumeProvider, string Where, string? EnginePath) Location(JsonElement spec)
    {
        if (ClusterKubectl.Text(spec, "csi", "driver") is { } driver)
        {
            if (driver != "nfs.csi.k8s.io") return (VolumeProvider.Other, $"CSI {driver}: {ClusterKubectl.Text(spec, "csi", "volumeHandle")}", null);
            var attributes = ClusterKubectl.At(spec, "csi", "volumeAttributes") ?? default;
            var server = Attribute(attributes, "server") ?? "";
            var path = Join(Attribute(attributes, "share"), Attribute(attributes, "subdir"));
            return Nfs(server, path);
        }
        if (ClusterKubectl.Text(spec, "nfs", "server") is { } nfsServer)
            return Nfs(nfsServer, ClusterKubectl.Text(spec, "nfs", "path") ?? "/");
        if ((ClusterKubectl.Text(spec, "hostPath", "path") ?? ClusterKubectl.Text(spec, "local", "path")) is { } hostPath)
        {
            if (hostPath.StartsWith(SharedStorage.NodePath + "/", StringComparison.Ordinal))
            {
                var onEngine = SharedStorage.HostPath + hostPath[SharedStorage.NodePath.Length..];
                return (VolumeProvider.SharedFolder, onEngine, onEngine);
            }
            return Node(spec) is { } node
                ? (VolumeProvider.NodeLocal, $"{hostPath} on node {node}", null)
                : (VolumeProvider.NodeLocal, hostPath, null);
        }
        return (VolumeProvider.Other, "-", null);
    }

    // The export's root is the dockyard-nfs volume, so a path on it is a folder of that volume on the engine.
    static (VolumeProvider, string, string?) Nfs(string server, string path)
    {
        var where = $"{server}:/{path.Trim('/')}";
        var onEngine = server == NfsStorage.ContainerName ? Join(NfsStorage.EngineFolder, path) : null;
        return (VolumeProvider.Nfs, where, onEngine);
    }

    // kind's local-path volumes are pinned to the node whose disk holds them.
    static string? Node(JsonElement spec)
    {
        if (ClusterKubectl.At(spec, "nodeAffinity", "required", "nodeSelectorTerms") is not { ValueKind: JsonValueKind.Array } terms) return null;
        foreach (var term in terms.EnumerateArray())
            if (ClusterKubectl.At(term, "matchExpressions") is { ValueKind: JsonValueKind.Array } expressions)
                foreach (var e in expressions.EnumerateArray())
                    if (ClusterKubectl.Text(e, "key") == "kubernetes.io/hostname" && Strings(ClusterKubectl.At(e, "values")) is [var node, ..])
                        return node;
        return null;
    }

    // The NFS driver writes its parameters in the case the storage class gave them.
    static string? Attribute(JsonElement attributes, string name) =>
        attributes.ValueKind != JsonValueKind.Object ? null
        : attributes.EnumerateObject().FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Value is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;

    static string Join(string? a, string? b) =>
        "/" + string.Join('/', new[] { a, b }.SelectMany(p => (p ?? "").Split('/', StringSplitOptions.RemoveEmptyEntries)));

    static List<string> Strings(JsonElement? array) => array is { ValueKind: JsonValueKind.Array } a
        ? [.. a.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!)]
        : [];

    // Where this computer opens the files: through WSL's share for Dockyard's engine on Windows, and on a Linux host the
    // shared folder itself (the NFS volume is under Docker's root-only folder there). macOS reaches nothing inside its VM.
    // Only a path of plain names below the engine's folders, so a volume made by hand cannot point anywhere else.
    public static string? HostFolder(ClusterVolume volume, bool wslEngine, bool linuxHost)
    {
        if (volume.EnginePath is not { } path || !SafePath().IsMatch(path)) return null;
        return volume.Provider switch
        {
            VolumeProvider.SharedFolder when wslEngine => SharedStorage.WslFolder(path),
            VolumeProvider.SharedFolder when linuxHost => path,
            VolumeProvider.Nfs when wslEngine => SharedStorage.WslFolder(path),
            _ => null,
        };
    }

    [GeneratedRegex(@"^(/(?!\.\.?(/|$))[A-Za-z0-9._-]+)+$")]
    private static partial Regex SafePath();
}
