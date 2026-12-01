import Foundation
#if canImport(Darwin)
import Darwin
#else
import Glibc
#endif

/// Exposes the guest's docker socket on the Mac.
public final class DockerSocketServer {
    let listener: Int32

    public init(path: String, guestPort: UInt32 = VsockPort.docker, gate: WakeGate? = nil, connector: @escaping GuestConnector) throws {
        listener = try Sockets.listenUnix(path: path)
        Sockets.acceptLoop(listener) { client in
            func forward(_ head: Data) {
                connector(guestPort) { guest in
                    guard let guest else { close(client); return }
                    guard head.isEmpty || Sockets.writeAll(guest, head) else { close(client); close(guest); return }
                    Sockets.pump(client, guest)
                }
            }
            guard let gate, gate.asleep else { forward(Data()); return }
            Thread.detachNewThread { gate.admit(client, proceed: forward) }
        }
    }

    public func stop() { Sockets.stop(listener) }
}
