using System.Net;

namespace Dockyard.Agent;

// A kind cluster's LoadBalancer services on 80 and 443, as kind's cloud provider runs them: an Envoy container each.
sealed record ClusterIngress(string Cluster, IPAddress? Http, IPAddress? Https);
