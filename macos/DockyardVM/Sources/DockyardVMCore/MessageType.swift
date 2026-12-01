import Foundation
#if canImport(Darwin)
import Darwin
#else
import Glibc
#endif

/// Only a control message's type, to name what could not be read.
struct MessageType: Decodable {
    let type: String?
}
