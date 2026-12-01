import Foundation
#if canImport(Darwin)
import Darwin
#else
import Glibc
#endif

/// Container domains on this Mac: they resolve to the address below, a loopback alias Dockyard's LaunchDaemon adds at boot,
/// where ports 80 and 443 lead to the proxy's relay entry points in the guest. An address nothing else uses cannot clash
/// with a server, or a published port, on 127.0.0.1:80.
public enum DomainRelay {
    public static let address = AgentContract.domainRelayAddress
    public static let ports = AgentContract.domainRelayPorts
}
