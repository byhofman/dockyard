import Foundation
#if canImport(Darwin)
import Darwin
#else
import Glibc
#endif

/// Decides how much memory the guest keeps, so memory it does not use goes back to macOS.
public struct BalloonPolicy {
    public let minimumMiB: UInt64
    public let maximumMiB: UInt64
    public let headroomMiB: UInt64
    public let lowWaterMiB: UInt64
    public let stepMiB: UInt64

    public init(maximumMiB: UInt64, minimumMiB: UInt64 = 1024, headroomMiB: UInt64 = 768, lowWaterMiB: UInt64 = 512, stepMiB: UInt64 = 256) {
        self.maximumMiB = maximumMiB
        self.minimumMiB = min(minimumMiB, maximumMiB)
        self.headroomMiB = headroomMiB
        self.lowWaterMiB = lowWaterMiB
        self.stepMiB = stepMiB
    }

    /// The guest reports MemAvailable inside its current allowance; returns a new allowance, or nil to keep it.
    public func target(currentMiB: UInt64, availableKb: UInt64) -> UInt64? {
        let availableMiB = availableKb / 1024
        let desired: UInt64
        if availableMiB < lowWaterMiB {
            desired = currentMiB + max(1024, lowWaterMiB - availableMiB + headroomMiB)
        } else {
            let used = currentMiB > availableMiB ? currentMiB - availableMiB : 0
            desired = used + headroomMiB
        }
        let clamped = min(max(desired, minimumMiB), maximumMiB)
        let delta = clamped > currentMiB ? clamped - currentMiB : currentMiB - clamped
        return delta >= stepMiB || (clamped > currentMiB && availableMiB < lowWaterMiB) ? clamped : nil
    }
}
