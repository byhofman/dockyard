import Foundation
import XCTest
@testable import DockyardVMCore
#if canImport(Darwin)
import Darwin
#else
import Glibc
#endif

/// A guest stand-in: every connector call gets one end of a socketpair; `guest` handles the other end.
final class FakeGuest {
    let guest: (UInt32, Int32) -> Void
    init(_ guest: @escaping (UInt32, Int32) -> Void) { self.guest = guest }

    var connector: GuestConnector {
        { port, completion in
            var fds: [Int32] = [0, 0]
            #if canImport(Darwin)
            let type = SOCK_STREAM
            #else
            let type = Int32(SOCK_STREAM.rawValue)
            #endif
            guard socketpair(AF_UNIX, type, 0, &fds) == 0 else { completion(nil); return }
            let other = fds[1]
            Thread.detachNewThread { self.guest(port, other) }
            completion(fds[0])
        }
    }
}
