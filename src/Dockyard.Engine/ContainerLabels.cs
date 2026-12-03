namespace Dockyard.Engine;

// The labels on containers Dockyard makes for itself, and the one rule for which of them the user is shown.
public static class ContainerLabels
{
    // Throwaway: a volume or image holder, a scan. Never shown, never imported, never given a domain.
    public const string Helper = "dockyard.helper";
    // A service Dockyard runs for itself: dockyard-dns, -proxy, -etcd, kind's cloud provider, dockyard-nfs. Shown under
    // Dockyard's own row, not managed by the user, and not counted as use of the engine.
    public const string Service = "dockyard.service";
    // kind's own label on a cluster's node containers.
    public const string KindCluster = "io.x-k8s.kind.cluster";

    public static bool IsHidden(IReadOnlyDictionary<string, string>? labels) => labels?.ContainsKey(Helper) == true;

    public static bool IsService(IReadOnlyDictionary<string, string>? labels) => labels?.ContainsKey(Service) == true;
}
