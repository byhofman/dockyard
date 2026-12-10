import Foundation
#if canImport(Darwin)
import Darwin
#else
import Glibc
#endif

/// Decides how much memory the guest keeps, so memory it does not use goes back to macOS. It never takes the guest below
/// `minimumMiB`, keeps `headroomMiB` free above what is used, and once less than `lowWaterMiB` is available it gives back
/// at least `growMiB` at once: a burst of container starts must not wait for several reports to get its memory back.
public struct BalloonPolicy {
    public let minimumMiB: UInt64
    public let maximumMiB: UInt64
    public let headroomMiB: UInt64
    public let lowWaterMiB: UInt64
    public let stepMiB: UInt64
    public let growMiB: UInt64

    public init(maximumMiB: UInt64, minimumMiB: UInt64 = 2048, headroomMiB: UInt64 = 1024, lowWaterMiB: UInt64 = 768, stepMiB: UInt64 = 256,
                growMiB: UInt64 = 1536) {
        self.maximumMiB = maximumMiB
        self.minimumMiB = min(minimumMiB, maximumMiB)
        self.headroomMiB = headroomMiB
        self.lowWaterMiB = lowWaterMiB
        self.stepMiB = stepMiB
        self.growMiB = growMiB
    }

    /// The guest reports MemAvailable inside its current allowance; returns a new allowance, or nil to keep it.
    public func target(currentMiB: UInt64, availableKb: UInt64) -> UInt64? {
        let availableMiB = availableKb / 1024
        let desired: UInt64
        if availableMiB < lowWaterMiB {
            desired = currentMiB + max(growMiB, lowWaterMiB - availableMiB + headroomMiB)
        } else {
            let used = currentMiB > availableMiB ? currentMiB - availableMiB : 0
            desired = used + headroomMiB
        }
        let clamped = min(max(desired, minimumMiB), maximumMiB)
        let delta = clamped > currentMiB ? clamped - currentMiB : currentMiB - clamped
        return delta >= stepMiB || (clamped > currentMiB && availableMiB < lowWaterMiB) ? clamped : nil
    }
}
