using System.Net;

namespace Dockyard.Engine;

// Addresses that only exist inside the engine's Linux, so they cannot clash with anything on the user's networks.
public static class GuestAddresses
{
    public const string DnsAddress = "198.19.250.1";
    public const string HostAddress = "198.19.250.254";
    public static readonly IPAddress Dns = IPAddress.Parse(DnsAddress);
    public static readonly IPAddress Host = IPAddress.Parse(HostAddress);
    public const string Subnet = "198.19.250.0/24";
    public const int HostProxyPort = 2378;
    public const int DomainHttpPort = 2380;
    public const int DomainHttpsPort = 2381;
    public const int RelayHttpPort = 2382;
    public const int RelayHttpsPort = 2383;
    public const int RelayDnsPort = 2353;
    public const int ContainerDnsPort = 2354;
    // Where dockyard-proxy sends what it has no route for, so the agent can say why.
    public const int ExplainPort = 2384;
    // dockyard-etcd, where external-dns in each kind cluster publishes names; its peer port stays on loopback.
    public const int EtcdPort = 2379;
    public const int EtcdPeerPort = 2390;

    // Where the host's browser finds domains where it cannot use the engine's own address: all of 127/8 is loopback,
    // and an address nothing else uses cannot clash with a server on 127.0.0.1:80, such as another Docker app's.
    public const string HostLoopbackAddress = "127.77.0.1";
    public static readonly IPAddress HostLoopback = IPAddress.Parse(HostLoopbackAddress);
    // Ports 80 and 443 on HostLoopback, relayed by dockyard-host to the proxy's relay entry points.
    public static readonly IReadOnlyList<(int Port, int Target)> HostLoopbackRelays = [(80, RelayHttpPort), (443, RelayHttpsPort)];
    // On the Mac dockyard-host answers container domains to macOS here, on 127.0.0.1.
    public const int MacDomainDnsPort = 15353;

    public static readonly HashSet<string> HostNames = ["host.docker.internal", "gateway.docker.internal"];

    public static IPAddress? Resolve(string name) => HostNames.Contains(name) ? Host : null;

    // What host.docker.internal never reaches on the host: Docker's own TCP ports and Dockyard's, whose services are for
    // the host and the tray, not for any image a container runs.
    public static readonly IReadOnlySet<int> RefusedOnHost = new HashSet<int>
    {
        VsockPorts.Docker, VsockPorts.Forward, VsockPorts.Control, HostProxyPort, VsockPorts.Api, DomainHttpPort, DomainHttpsPort,
        RelayHttpPort, RelayHttpsPort, RelayDnsPort, ContainerDnsPort, ExplainPort,
    };

    // dockyard-host refuses these itself on the Mac, where its DNS relay is one more of Dockyard's own.
    public static readonly IReadOnlySet<int> RefusedOnMac = new HashSet<int>(RefusedOnHost) { MacDomainDnsPort };
}
