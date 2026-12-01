namespace Dockyard.Kind;

// The load balancer gives LoadBalancer services an address; Ports are the host ports on 127.0.0.1 its services get.
sealed record ClusterDefinition(string Yaml, ClusterStorage Storage, IReadOnlyList<string> Addons, bool LoadBalancer = true, IReadOnlyList<int>? Ports = null, string? KubernetesVersion = null)
{
    // None: <host>.<cluster>.dockyard.internal reaches a cluster's ingress by name on 80 and 443, which fixed ports would take.
    public static readonly IReadOnlyList<int> DefaultPorts = [];

    public bool SharedStorage => Storage == ClusterStorage.HostFolder;
    public IReadOnlyList<int> LoadBalancerPorts => LoadBalancer ? Ports ?? DefaultPorts : [];
    public IReadOnlyList<ClusterAddon> AddonList => ClusterAddons.All.Where(a => Addons.Contains(a.Release)).ToList();
}
