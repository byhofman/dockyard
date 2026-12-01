import Foundation
#if canImport(Darwin)
import Darwin
#else
import Glibc
#endif

/// The guest's network: gvproxy, a user-space stack that opens the guest's connections as this user's own sockets and
/// answers its DNS through macOS's resolver. Apple's NAT attachment would make macOS run its DNS proxy on port 53 for as
/// long as the VM runs, and Cloudflare WARP and other DNS proxies cannot start next to that.
public enum UserNetwork {
    public static let subnet = "192.168.127.0/24"
    public static let gateway = "192.168.127.1"
    public static let guest = "192.168.127.2"
    /// gvproxy maps this address to the Mac's 127.0.0.1; the agent blocks it, so host.docker.internal and its refused
    /// ports stay the only way from a container to this Mac.
    public static let macLoopback = AgentContract.macLoopbackNat
    /// The first datagram from a vfkit-style client, by which gvproxy learns where to send the guest's frames.
    public static let handshake = Data("VFKT".utf8)

    /// No forwards and no DNS zones of gvproxy's own: published ports go over vsock, and names are the agent's.
    public static func config(socket: String, macAddress: String?, logFile: String) -> String {
        var lines = [
            "log-level: info",
            "log-file: \(logFile)",
            "interfaces:",
            "  vfkit: unixgram://\(socket)",
            "stack:",
            "  mtu: 1500",
            "  subnet: \(subnet)",
            "  gatewayIP: \(gateway)",
            "  deviceIP: \(guest)",
            "  hostIP: \(macLoopback)",
        ]
        if let macAddress {
            lines += ["  dhcpStaticLeases:", "    \(guest): \(macAddress)"]
        }
        return lines.joined(separator: "\n") + "\n"
    }

    /// Dockyard's own copy next to the helper wins over the one setup put in ~/.dockyard/bin.
    public static func locate(helperDirectory: String, home: String, exists: (String) -> Bool) -> String? {
        [helperDirectory + "/gvproxy", home + "/.dockyard/bin/gvproxy"].first(where: exists)
    }
}
