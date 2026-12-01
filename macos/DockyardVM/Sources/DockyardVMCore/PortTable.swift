import Foundation
#if canImport(Darwin)
import Darwin
#else
import Glibc
#endif

public enum PortTable {
    /// Listeners to open and close so the Mac exposes exactly the ports the guest publishes.
    public static func reconcile(open current: Set<PublishedPort>, desired: [PublishedPort]) -> (open: [PublishedPort], close: [PublishedPort]) {
        let wanted = Set(desired)
        let toOpen = wanted.subtracting(current).sorted { ($0.port, $0.protocol) < ($1.port, $1.protocol) }
        let toClose = current.subtracting(wanted).sorted { ($0.port, $0.protocol) < ($1.port, $1.protocol) }
        return (toOpen, toClose)
    }
}
