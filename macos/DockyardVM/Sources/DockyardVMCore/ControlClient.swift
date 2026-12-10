import Foundation
#if canImport(Darwin)
import Darwin
#else
import Glibc
#endif

/// Talks to dockyard-agent's control port: ports and memory in, clock and stop out. Reconnects while the VM runs.
public final class ControlClient {
    let connector: GuestConnector
    let log: (String) -> Void
    let onMessage: (ControlMessage) -> Void
    let lock = NSLock()
    var fd: Int32 = -1
    var running = true

    public init(connector: @escaping GuestConnector, log: @escaping (String) -> Void, onMessage: @escaping (ControlMessage) -> Void) {
        self.connector = connector
        self.log = log
        self.onMessage = onMessage
    }

    public func start() { connect() }

    public func send(_ message: ControlMessage) {
        lock.lock(); let current = fd; lock.unlock()
        if current >= 0 { _ = Sockets.writeAll(current, message.line()) }
    }

    public func stop() {
        lock.lock(); running = false; let current = fd; fd = -1; lock.unlock()
        if current >= 0 { shutdown(current, Int32(SHUT_RDWR)); close(current) }
    }

    func connect() {
        // A retry can come due after the VM it was for is gone, and its connector with it.
        lock.lock(); let wanted = running; lock.unlock()
        guard wanted else { return }
        connector(VsockPort.control) { [self] guest in
            lock.lock(); let active = running; lock.unlock()
            guard active else { if let guest { close(guest) }; return }
            guard let guest else {
                DispatchQueue.global().asyncAfter(deadline: .now() + 0.5) { self.connect() }
                return
            }
            lock.lock(); fd = guest; lock.unlock()
            Thread.detachNewThread { self.read(guest) }
        }
    }

    func read(_ guest: Int32) {
        var lines = LineBuffer()
        var buffer = [UInt8](repeating: 0, count: 16 * 1024)
        // A line that cannot be read is logged once per stretch of them, and per kind of message.
        var failing: Set<String> = []
        while true {
            let count = buffer.withUnsafeMutableBytes { Glue.read(guest, $0.baseAddress, $0.count) }
            if count <= 0 { break }
            for line in lines.append(Data(buffer.prefix(count))) {
                do {
                    let message = try JSONDecoder().decode(ControlMessage.self, from: Data(line.utf8))
                    if failing.remove(message.type) != nil { log("control: \(message.type) messages from the agent are read again") }
                    onMessage(message)
                } catch {
                    let type = (try? JSONDecoder().decode(MessageType.self, from: Data(line.utf8)))?.type
                    if failing.insert(type ?? "").inserted {
                        log("control: cannot read a \(type ?? "malformed") message from the agent, dropped: \(error)")
                    }
                }
            }
        }
        lock.lock(); let reconnect = running && fd == guest; if fd == guest { fd = -1 }; lock.unlock()
        close(guest)
        if reconnect { DispatchQueue.global().asyncAfter(deadline: .now() + 0.5) { self.connect() } }
    }
}
