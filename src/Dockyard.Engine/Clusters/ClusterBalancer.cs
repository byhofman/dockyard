namespace Dockyard.Engine;

// A load balancer of a cluster as kind's cloud provider runs it: the Envoy container of one service, and its TCP ports.
public sealed record ClusterBalancer(string Service, string Container, IReadOnlyList<int> TcpPorts);
