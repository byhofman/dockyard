using Dockyard.Dashboard.Common;

namespace Dockyard.Dashboard.Features.Clusters;

// The fixed ports of a cluster's load balancer, as the create and load balancer dialogs ask for them.
static class ClusterPorts
{
    // cluster: the one the ports are for, null for one still to be made; others: the clusters whose ports it may share.
    public static DialogField Field(IReadOnlyList<int> ports, string? cluster, Func<IEnumerable<KindCluster>> others) =>
        new("Fixed ports on 127.0.0.1, if any", string.Join(", ", ports), "none, or such as 8080, 8443")
        {
            Validate = text => ClusterDefinitions.ParsePorts(text) is null ? "A list of ports, such as 8080, 8443, or nothing" : null,
            Warn = text => ClusterDefinitions.ParsePorts(text) is not { } list ? null
                : others().Where(c => c.Name != cluster).Select(c => (c.Name, Ports: ClusterDefinitions.Load(c.Name)?.LoadBalancerPorts ?? []))
                    .SelectMany(o => o.Ports.Intersect(list).Select(p => $"Port {p} is also cluster {o.Name}'s: while both have a service on it, the first by name gets it and the other keeps the port Docker picks"))
                    .FirstOrDefault(),
        };
}
