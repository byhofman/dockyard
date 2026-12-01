import Foundation
#if canImport(Darwin)
import Darwin
#else
import Glibc
#endif

/// The resource saver's settings, from Dockyard's settings file, which the .NET apps keep in ApplicationData
/// (~/.config on macOS). Read at every memory report, so a change applies within seconds. Nil is never.
public struct IdleSettings: Equatable {
    public var freeAfterSeconds: Int64?
    public var stopAfterSeconds: Int64?

    public static let defaultFreeMinutes = AgentContract.defaultFreeMinutes

    public init(freeAfterSeconds: Int64?, stopAfterSeconds: Int64?) {
        self.freeAfterSeconds = freeAfterSeconds
        self.stopAfterSeconds = stopAfterSeconds
    }

    public static func path(home: String, environment: [String: String]) -> String {
        let config = environment["XDG_CONFIG_HOME"].flatMap { $0.isEmpty ? nil : $0 } ?? home + "/.config"
        return config + "/Dockyard/settings.json"
    }

    public static func read(path: String) -> IdleSettings {
        let object = (try? Data(contentsOf: URL(fileURLWithPath: path)))
            .flatMap { try? JSONSerialization.jsonObject(with: $0) as? [String: Any] } ?? [:]
        func seconds(_ key: String, _ fallback: Int64) -> Int64? {
            let minutes = (object[key] as? NSNumber)?.int64Value ?? fallback
            return minutes > 0 ? minutes * 60 : nil
        }
        return IdleSettings(freeAfterSeconds: seconds(AgentContract.freeMemoryAfterMinutesKey, defaultFreeMinutes), stopAfterSeconds: seconds(AgentContract.stopEngineAfterMinutesKey, AgentContract.defaultStopMinutes))
    }

    public func stopDue(idleSeconds: Int64?) -> Bool {
        guard let idle = idleSeconds, let after = stopAfterSeconds else { return false }
        return idle >= after
    }
}
