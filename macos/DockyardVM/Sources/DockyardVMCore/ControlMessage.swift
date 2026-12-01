import Foundation
#if canImport(Darwin)
import Darwin
#else
import Glibc
#endif

/// Newline-delimited JSON shared with dockyard-agent.
public struct ControlMessage: Codable, Equatable {
    public var type: String
    public var ports: [PublishedPort]?
    public var totalKb: UInt64?
    public var availableKb: UInt64?
    public var unixNs: Int64?
    /// To the agent: free memory after this long idle, 0 for never.
    public var freeAfterSeconds: Int64?
    /// From the agent, with memory: how long the engine has been idle, nil while it is in use.
    public var idleSeconds: Int64?

    public init(type: String, ports: [PublishedPort]? = nil, totalKb: UInt64? = nil, availableKb: UInt64? = nil, unixNs: Int64? = nil,
                freeAfterSeconds: Int64? = nil, idleSeconds: Int64? = nil) {
        self.type = type
        self.ports = ports
        self.totalKb = totalKb
        self.availableKb = availableKb
        self.unixNs = unixNs
        self.freeAfterSeconds = freeAfterSeconds
        self.idleSeconds = idleSeconds
    }

    public static func saver(_ settings: IdleSettings) -> ControlMessage {
        ControlMessage(type: ControlType.saver, freeAfterSeconds: settings.freeAfterSeconds ?? 0)
    }

    public static func clock(now: Date) -> ControlMessage {
        ControlMessage(type: ControlType.clock, unixNs: Int64(now.timeIntervalSince1970 * 1_000_000_000))
    }

    public static let stop = ControlMessage(type: ControlType.stop)

    public func line() -> Data {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.sortedKeys]
        var data = (try? encoder.encode(self)) ?? Data()
        data.append(0x0A)
        return data
    }
}
