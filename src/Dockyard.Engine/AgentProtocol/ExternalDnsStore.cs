namespace Dockyard.Engine;

// dockyard-etcd, where external-dns in each kind cluster writes its names in the CoreDNS provider's layout, under a prefix
// per cluster, and the agent reads them. Kind's nodes reach it on the engine's own address through their gateway.
public static class ExternalDnsStore
{
    public const string Prefix = "/dockyard/";
    public static readonly string Endpoint = $"http://{GuestAddresses.DnsAddress}:{GuestAddresses.EtcdPort}";

    public static string ClusterPrefix(string cluster) => $"{Prefix}{cluster}/";
}
