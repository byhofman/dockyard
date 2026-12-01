namespace Dockyard.Engine;

// What the agent made of a cluster's ports: those forwarded, those another cluster had first, those another program holds
// on the host, and why its forwarder did not start.
public sealed record ClusterStatus(string Cluster, IReadOnlyList<ClusterForward> Forwards, IReadOnlyList<TakenPort> Taken, IReadOnlyList<int> Busy, string? Error = null);
