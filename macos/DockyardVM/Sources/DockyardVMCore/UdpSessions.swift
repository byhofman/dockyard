import Foundation
#if canImport(Darwin)
import Darwin
#else
import Glibc
#endif

/// One stream to the guest per sender. Anyone who can reach a published UDP port can send from many addresses, so there
/// are at most `limit` of them: a sender quiet for `idle`, or else the quietest, makes way for a new one.
final class UdpSessions {
    let listener: Int32
    let port: PublishedPort
    let connector: GuestConnector
    let limit: Int
    let idle: TimeInterval
    let lock = NSLock()
    var streams: [Data: Int32] = [:]
    var lastSeen: [Data: Date] = [:]

    init(listener: Int32, port: PublishedPort, connector: @escaping GuestConnector, limit: Int = 256, idle: TimeInterval = 180) {
        self.listener = listener
        self.port = port
        self.connector = connector
        self.limit = limit
        self.idle = idle
    }

    /// The streams to end before one more starts at `now`; ending one makes its reply thread let it go.
    func makeRoom(now: Date) -> [Int32] {
        lock.lock(); defer { lock.unlock() }
        var ending = lastSeen.filter { now.timeIntervalSince($0.value) > idle }.map(\.key)
        if streams.count - ending.count >= limit, let quietest = lastSeen.filter({ !ending.contains($0.key) }).min(by: { $0.value < $1.value })?.key {
            ending.append(quietest)
        }
        return ending.compactMap { client in
            lastSeen[client] = nil
            return streams.removeValue(forKey: client)
        }
    }

    func run() {
        var buffer = [UInt8](repeating: 0, count: 65536)
        while true {
            var from = sockaddr_storage()
            var length = socklen_t(MemoryLayout<sockaddr_storage>.size)
            let count = withUnsafeMutablePointer(to: &from) { pointer in
                pointer.withMemoryRebound(to: sockaddr.self, capacity: 1) { address in
                    buffer.withUnsafeMutableBytes { recvfrom(listener, $0.baseAddress, $0.count, 0, address, &length) }
                }
            }
            if count < 0 { return }
            let client = withUnsafeBytes(of: &from) { Data($0.prefix(Int(length))) }
            let frame = UdpFrame.encode(Data(buffer.prefix(count)))
            lock.lock()
            let existing = streams[client]
            if existing != nil { lastSeen[client] = Date() }
            lock.unlock()
            if let existing {
                _ = Sockets.writeAll(existing, frame)
                continue
            }
            for stale in makeRoom(now: Date()) { shutdown(stale, Int32(SHUT_RDWR)) }
            connector(VsockPort.forward) { [self] guest in
                guard let guest, Sockets.writeAll(guest, Data(port.forwardHeader.utf8)), Sockets.writeAll(guest, frame) else { return }
                lock.lock(); streams[client] = guest; lastSeen[client] = Date(); lock.unlock()
                Thread.detachNewThread { self.replies(from: guest, to: client) }
            }
        }
    }

    func replies(from guest: Int32, to client: Data) {
        var pending = Data()
        var buffer = [UInt8](repeating: 0, count: 65536)
        while true {
            let count = buffer.withUnsafeMutableBytes { read(guest, $0.baseAddress, $0.count) }
            if count <= 0 { break }
            pending.append(contentsOf: buffer.prefix(count))
            while let datagram = UdpFrame.decode(&pending) {
                datagram.withUnsafeBytes { payload in
                    client.withUnsafeBytes { address in
                        _ = sendto(listener, payload.baseAddress, payload.count, 0,
                                   address.baseAddress!.assumingMemoryBound(to: sockaddr.self), socklen_t(client.count))
                    }
                }
            }
        }
        lock.lock()
        if streams[client] == guest { streams[client] = nil; lastSeen[client] = nil }
        lock.unlock()
        close(guest)
    }
}
