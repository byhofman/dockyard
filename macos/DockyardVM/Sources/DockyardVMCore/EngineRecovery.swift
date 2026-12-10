import Foundation

/// What dockyard-host does about an engine that stopped, or hung, without anyone asking: it starts it again at once, then
/// after each wait in `backoff`, and after `starts` failed starts in a row it stays stopped until someone starts it. An
/// engine that keeps being lost, `inWindow` times within `window`, also stays stopped: restarting it would only hide a
/// crash loop. Setup reads the wire line on run/vm.sock, which the tray, the dashboard and the CLI show.
public struct EngineRecovery {
    public static let backoff: [TimeInterval] = [30, 120]
    public static var starts: Int { backoff.count + 1 }
    public static let window: TimeInterval = 30 * 60
    public static let inWindow = 5

    public enum State: Equatable { case unhealthy, starting, restarted, gaveUp }

    public private(set) var state: State?
    public private(set) var text = ""
    var failures = 0
    var why = ""
    var lostAt = Date()
    var losses: [Date] = []
    let time: (Date) -> String

    public init(time: @escaping (Date) -> String = EngineRecovery.clock) {
        self.time = time
    }

    public static func clock(_ date: Date) -> String {
        let format = DateFormatter()
        format.dateFormat = "HH:mm"
        return format.string(from: date)
    }

    public var wire: String {
        switch state {
        case .unhealthy: return "\(VmControl.recoveryUnhealthy) \(text)"
        case .starting: return "\(VmControl.recoveryStarting) \(text)"
        case .restarted: return "\(VmControl.recoveryRestarted) \(text)"
        case .gaveUp: return "\(VmControl.recoveryGaveUp) \(text)"
        case nil: return VmControl.noRecovery
        }
    }

    public var isStarting: Bool { state == .starting }

    public mutating func unhealthy(_ problem: String, since: Date) {
        guard state != .starting else { return }
        state = .unhealthy
        text = "The Linux engine has not answered since \(time(since)) (\(problem)); Dockyard restarts it if it stays that way"
    }

    public mutating func answers() {
        if state == .unhealthy { clear() }
    }

    /// The engine is gone, or a start meant to bring it back failed: how long to wait before the next start, nil to give up.
    public mutating func lost(_ reason: String, at now: Date) -> TimeInterval? {
        if state == .starting {
            failures += 1
            guard failures < Self.starts else {
                return giveUp("it did not start again after \(Self.starts) tries: \(reason)")
            }
            let wait = Self.backoff[failures - 1]
            text = "The Linux engine stopped without being asked and did not start again (\(reason)); trying again in \(Self.seconds(wait))"
            return wait
        }
        losses = losses.filter { now.timeIntervalSince($0) < Self.window } + [now]
        why = reason
        lostAt = now
        failures = 0
        guard losses.count <= Self.inWindow else {
            return giveUp("it was lost \(losses.count) times in \(Int(Self.window / 60)) minutes, the last time because \(reason)")
        }
        state = .starting
        text = "The Linux engine stopped without being asked (\(reason)); starting it again (try 1 of \(Self.starts))"
        return 0
    }

    public mutating func started() {
        guard state == .starting else { return }
        state = .restarted
        failures = 0
        text = "The Linux engine stopped without being asked at \(time(lostAt)) (\(why)); Dockyard started it again"
    }

    /// A start or a stop someone asked for.
    public mutating func clear() {
        state = nil
        text = ""
        failures = 0
    }

    /// What the helper before this one wrote when it was stopped without being asked, and launchd started this one.
    public mutating func restartedByLaunchd(_ reason: String, at: Date) {
        lostAt = at
        why = reason
        state = .starting
        started()
    }

    mutating func giveUp(_ reason: String) -> TimeInterval? {
        state = .gaveUp
        text = "The Linux engine stopped without being asked and stays stopped until it is started: \(reason)"
        return nil
    }

    static func seconds(_ wait: TimeInterval) -> String {
        wait < 120 ? "\(Int(wait)) seconds" : "\(Int(wait / 60)) minutes"
    }
}
