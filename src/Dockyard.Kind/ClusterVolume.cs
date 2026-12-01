namespace Dockyard.Kind;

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
