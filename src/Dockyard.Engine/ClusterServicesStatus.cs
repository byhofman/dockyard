namespace Dockyard.Engine;

// Errors: what failed for every cluster, kind's cloud provider or dockyard-nfs.
public sealed record ClusterServicesStatus(IReadOnlyList<ClusterStatus> Clusters, IReadOnlyList<string> Errors);
