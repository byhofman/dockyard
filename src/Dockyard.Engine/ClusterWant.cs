namespace Dockyard.Engine;

// What the host wants per cluster, from its definition, which the engine's agent cannot read: kind's cloud provider for
// its LoadBalancer services, these ports on the host's 127.0.0.1, and dockyard-nfs.
public sealed record ClusterWant(string Cluster, bool LoadBalancer, IReadOnlyList<int> Ports, bool Nfs);
