using System.Net;

namespace Dockyard.Agent;

// A name a kind cluster's external-dns published: an Ingress host or an annotated LoadBalancer service.
sealed record ExternalRecord(string Cluster, string Name, IPAddress Address);
