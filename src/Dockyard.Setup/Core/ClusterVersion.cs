namespace Dockyard.Core;

sealed record ClusterVersion(string Cluster, SemVer Kubernetes);
