import Foundation
#if canImport(Darwin)
import Darwin
#else
import Glibc
#endif

/// Listens on the Mac for every port the guest publishes and pipes connections through the agent.
public final class PortForwarder {
    let connector: GuestConnector
    let log: (String) -> Void
    let lock = NSLock()
    var listeners: [PublishedPort: [Int32]] = [:]

    public init(connector: @escaping GuestConnector, log: @escaping (String) -> Void) {
        self.connector = connector
        self.log = log
    }

    public var open: Set<PublishedPort> {
        lock.lock(); defer { lock.unlock() }
        return Set(listeners.keys)
    }

    public func apply(_ desired: [PublishedPort]) {
        lock.lock(); defer { lock.unlock() }
        let change = PortTable.reconcile(open: Set(listeners.keys), desired: desired)
        for port in change.close {
            listeners.removeValue(forKey: port)?.forEach(Sockets.stop)
            log("stopped forwarding \(port.protocol)/\(port.port)")
        }
        for port in change.open {
            let wildcard = port.hostIp == "0.0.0.0"
            let datagram = port.protocol == "udp"
            let fd: Int32
            do {
                fd = try Sockets.listenInet(host: wildcard ? "0.0.0.0" : "127.0.0.1", port: port.port, datagram: datagram)
            } catch {
                log("cannot forward \(port.protocol)/\(port.port): \(error)")
                continue
            }
            var fds = [fd]
            // [::1] too: a URL with it, or a client that tries IPv6 first and does not fall back, finds the port. What
            // already holds the IPv6 side keeps it, and IPv4 still forwards.
            let v6 = wildcard ? "::" : "::1"
            do {
                fds.append(try Sockets.listenInet(host: v6, port: port.port, datagram: datagram))
            } catch {
                log("\(port.protocol)/\(port.port) on [\(v6)] stays with what holds it: \(error)")
            }
            listeners[port] = fds
            for listener in fds {
                if datagram { serveUdp(listener, port) } else { serveTcp(listener, port) }
            }
            log("forwarding \(port.protocol)/\(port.port) on \(port.hostIp)")
        }
    }

    public func stopAll() { apply([]) }

    /// Answers this Mac's lookups for container domains: the agent's DNS on 53 in the guest, on a high port on loopback
    /// that needs no privileges, and that /etc/resolver names so that no other name comes here.
    public func serveDns(hostPort: Int) throws {
        let fd = try Sockets.listenInet(host: "127.0.0.1", port: hostPort, datagram: true)
        serveUdp(fd, PublishedPort(protocol: "udp", hostIp: "127.0.0.1", port: 53))
    }

    /// Ports 80 and 443 on the domain relay's loopback alias, to the proxy's relay entry points in the guest. The alias
    /// comes from a LaunchDaemon that may run after this at login, or not at all when setup's administrator step was
    /// declined, so a port that cannot bind yet is tried again.
    public func serveDomainRelay(retry: TimeInterval = 15) {
        for (host, guest) in DomainRelay.ports { serveDomainRelay(host: host, guest: guest, retry: retry, logged: false) }
    }

    func serveDomainRelay(host: Int, guest: Int, retry: TimeInterval, logged: Bool) {
        do {
            let fd = try Sockets.listenInet(host: DomainRelay.address, port: host, datagram: false)
            serveTcp(fd, PublishedPort(protocol: "tcp", hostIp: DomainRelay.address, port: guest))
            if logged { log("container domains on this Mac are on for port \(host)") }
        } catch {
            if !logged { log("container domains on this Mac are off for port \(host) until \(DomainRelay.address) is on lo0: \(error)") }
            DispatchQueue.global().asyncAfter(deadline: .now() + retry) { [weak self] in
                self?.serveDomainRelay(host: host, guest: guest, retry: retry, logged: true)
            }
        }
    }

    func serveTcp(_ listener: Int32, _ port: PublishedPort) {
        Sockets.acceptLoop(listener) { [connector] client in
            connector(VsockPort.forward) { guest in
                guard let guest, Sockets.writeAll(guest, Data(port.forwardHeader.utf8)) else {
                    close(client)
                    if let guest { close(guest) }
                    return
                }
                Sockets.pump(client, guest)
            }
        }
    }

    func serveUdp(_ listener: Int32, _ port: PublishedPort) {
        let sessions = UdpSessions(listener: listener, port: port, connector: connector)
        Thread.detachNewThread { sessions.run() }
    }
}
