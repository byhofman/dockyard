import Foundation
#if canImport(Darwin)
import Darwin
#else
import Glibc
#endif

/// UDP datagrams over a stream: [length:2 big-endian][payload], as dockyard-agent expects.
public enum UdpFrame {
    public static func encode(_ payload: Data) -> Data {
        precondition(payload.count <= Int(UInt16.max))
        var frame = Data([UInt8(payload.count >> 8), UInt8(payload.count & 0xFF)])
        frame.append(payload)
        return frame
    }

    public static func decode(_ buffer: inout Data) -> Data? {
        guard buffer.count >= 2 else { return nil }
        let start = buffer.startIndex
        let length = Int(buffer[start]) << 8 | Int(buffer[start + 1])
        guard buffer.count >= 2 + length else { return nil }
        let payload = buffer.subdata(in: (start + 2)..<(start + 2 + length))
        buffer.removeSubrange(start..<(start + 2 + length))
        return payload
    }
}
