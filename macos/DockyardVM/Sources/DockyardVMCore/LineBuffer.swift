import Foundation
#if canImport(Darwin)
import Darwin
#else
import Glibc
#endif

/// Splits a byte stream into lines.
public struct LineBuffer {
    var pending = Data()

    public init() {}

    public mutating func append(_ data: Data) -> [String] {
        pending.append(data)
        var lines: [String] = []
        while let index = pending.firstIndex(of: 0x0A) {
            let line = pending[pending.startIndex..<index]
            lines.append(String(decoding: line, as: UTF8.self))
            pending.removeSubrange(pending.startIndex...index)
        }
        return lines
    }
}
