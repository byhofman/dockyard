import Foundation
import XCTest
@testable import DockyardVMCore
#if canImport(Darwin)
import Darwin
#else
import Glibc
#endif

final class Headers {
    let lock = NSLock()
    var values: [String] = []
    func append(_ value: String) { lock.lock(); values.append(value); lock.unlock() }
}
