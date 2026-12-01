import Foundation
#if canImport(Darwin)
import Darwin
#else
import Glibc
#endif

/// Opens a connection into the guest on a vsock port; nil when the guest is not reachable.
public typealias GuestConnector = (UInt32, @escaping (Int32?) -> Void) -> Void
