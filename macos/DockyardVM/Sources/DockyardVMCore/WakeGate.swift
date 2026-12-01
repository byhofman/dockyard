import Foundation
#if canImport(Darwin)
import Darwin
#else
import Glibc
#endif

/// The engine stopped for being idle, or not running yet: a docker command starts it and goes on once it runs, and
/// Dockyard's own apps are told it is stopped.
public final class WakeGate {
    public static let stoppedMessage = "The Linux engine stopped after being idle. The next docker command starts it again."
    let lock = NSLock()
    var closed: Bool
    let wake: (@escaping (String?) -> Void) -> Void

    /// wake starts the engine and calls back once it answers, with nil, or with why it did not start.
    public init(asleep: Bool, wake: @escaping (@escaping (String?) -> Void) -> Void) {
        closed = asleep
        self.wake = wake
    }

    public var asleep: Bool {
        get { lock.lock(); defer { lock.unlock() }; return closed }
        set { lock.lock(); closed = newValue; lock.unlock() }
    }

    /// On the client's own thread. Calls proceed with the head to send first, or answers the client and closes it.
    func admit(_ client: Int32, proceed: @escaping (Data) -> Void) {
        let head = RequestHead.read(client)
        guard !head.isEmpty else { close(client); return }
        guard !RequestHead.fromDockyard(head) else { refuse(client, WakeGate.stoppedMessage); return }
        wake { problem in
            if let problem { self.refuse(client, problem) } else { proceed(head) }
        }
    }

    func refuse(_ client: Int32, _ message: String) {
        _ = Sockets.writeAll(client, RequestHead.stopped(message))
        close(client)
    }
}
