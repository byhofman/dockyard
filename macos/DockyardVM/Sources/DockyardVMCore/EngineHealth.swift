import Foundation

/// Whether a running engine still answers. dockyard-host checks every `every` seconds that the docker daemon answers a ping
/// and that the agent still reports; a check that fails is no verdict yet, as a Mac waking from sleep or a heavily loaded
/// daemon can miss one. Failing `unhealthyAfter` checks in a row marks the engine unhealthy, and failing for
/// `restartAfter` seconds restarts its VM.
public struct EngineHealth {
    public static let every: TimeInterval = 15
    public static let pingTimeout: TimeInterval = 10
    public static let silentFor: TimeInterval = 45
    public static let unhealthyAfter = 2
    public static let restartAfter: TimeInterval = 120

    public enum Verdict: Equatable {
        case healthy
        case recovered
        case failing(String)
        case unhealthy(String)
        case restart(String)
    }

    var failures = 0
    public private(set) var failingSince: Date?

    public init() {}

    public var unhealthy: Bool { failures >= Self.unhealthyAfter }

    public mutating func check(problem: String?, now: Date) -> Verdict {
        guard let problem else {
            let was = failures
            reset()
            return was > 0 ? .recovered : .healthy
        }
        failures += 1
        let since = failingSince ?? now
        failingSince = since
        guard failures >= Self.unhealthyAfter else { return .failing(problem) }
        let seconds = now.timeIntervalSince(since)
        return seconds >= Self.restartAfter ? .restart("not answering for \(Int(seconds)) seconds: \(problem)") : .unhealthy(problem)
    }

    public mutating func reset() {
        failures = 0
        failingSince = nil
    }

    /// Nil while the agent reports; it sends its memory every few seconds.
    public static func silence(lastHeard: Date, now: Date) -> String? {
        let seconds = now.timeIntervalSince(lastHeard)
        return seconds >= silentFor ? "the agent in the VM has sent nothing for \(Int(seconds)) seconds" : nil
    }
}
