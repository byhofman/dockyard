import Foundation

/// Whether an engine that has not answered since its VM booted still may. dockyard-host asks at every health check, so a
/// guest that hung before its agent ran is restarted like one that hung later. A Mac under heavy load boots slowly, so
/// whoever waits hears of it well before the restart.
public enum BootHealth {
    public static let answerWithin: TimeInterval = 90
    public static let restartAfter: TimeInterval = 180

    public enum Verdict: Equatable {
        case booting
        case late(String)
        case restart(String)
    }

    /// The time a boot counts from, moved on by the time the Mac slept: no checks ran then, and the guest did not either.
    public static func countedFrom(bootedAt: Date, lastCheck: Date?, now: Date) -> Date {
        let gap = now.timeIntervalSince(max(lastCheck ?? bootedAt, bootedAt))
        return gap > 3 * EngineHealth.every ? bootedAt + gap : bootedAt
    }

    public static func check(bootedAt: Date, now: Date) -> Verdict {
        let seconds = now.timeIntervalSince(bootedAt)
        if seconds >= restartAfter { return .restart("it did not answer within \(Int(restartAfter)) seconds of booting") }
        if seconds >= answerWithin { return .late("did not answer within \(Int(answerWithin)) seconds of booting") }
        return .booting
    }
}
