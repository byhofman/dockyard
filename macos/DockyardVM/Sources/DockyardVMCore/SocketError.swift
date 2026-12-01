import Foundation
#if canImport(Darwin)
import Darwin
#else
import Glibc
#endif

public struct SocketError: Error, CustomStringConvertible {
    public let operation: String
    public let code: Int32
    public var description: String { "\(operation): \(String(cString: strerror(code)))" }
}
