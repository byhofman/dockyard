namespace Dockyard.Dashboard.Store;

sealed record LoadBalancer(string Service, string Address, IReadOnlyList<PublishedPort> Ports, string Container = "")
{
    public bool HasAddress => Address.Length > 0;
    public string PortsText => string.Join(", ", Ports.Select(p => $"{p.ContainerPort}/{p.Protocol.ToLowerInvariant()}"));
}
