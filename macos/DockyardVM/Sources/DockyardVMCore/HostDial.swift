import Foundation
#if canImport(Darwin)
import Darwin
#else
import Glibc
#endif

/// A connection the guest opened to reach a service on the Mac: host.docker.internal.
public enum HostDial {
    /// Reads "tcp <port>\n" from the guest and connects it to that port on this Mac's loopback, over IPv4 or IPv6
    /// because dev servers often bind only one of them. Nothing but loopback is reachable this way.
    public static func serve(_ guest: Int32, connect: @escaping (Int) -> Int32? = Sockets.connectLoopback) {
        Thread.detachNewThread {
            guard let port = readPort(guest), !refused.contains(port), let host = connect(port) else {
                close(guest)
                return
            }
            Sockets.pump(guest, host)
        }
    }

    /// Docker's own TCP ports and Dockyard's, as the agent refuses them on Linux and Windows: they are for this Mac, not
    /// for any image a container runs, and the relay that answers container domains to macOS.
    static let refused = AgentContract.refusedOnMac

    static func readPort(_ fd: Int32) -> Int? {
        var line = [UInt8]()
        var byte: UInt8 = 0
        while line.count < 16 {
            guard Glue.read(fd, &byte, 1) == 1 else { return nil }
            if byte == 0x0A {
                let parts = String(decoding: line, as: UTF8.self).split(separator: " ")
                guard parts.count == 2, parts[0] == "tcp", let port = Int(parts[1]), AgentContract.portRange.contains(port) else { return nil }
                return port
            }
            line.append(byte)
        }
        return nil
    }
}
