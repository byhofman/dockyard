import Foundation
#if canImport(Darwin)
import Darwin
#else
import Glibc
#endif

/// The first request on a connection to the docker socket, read before it is passed on: Dockyard's own apps say who they
/// are in User-Agent, and they poll the engine whether anyone uses it or not.
public enum RequestHead {
    /// Up to and including the blank line after the headers, or what came before the client stopped sending.
    public static func read(_ fd: Int32) -> Data {
        var head = Data()
        var byte: UInt8 = 0
        while head.count < 64 * 1024, Glue.read(fd, &byte, 1) == 1 {
            head.append(byte)
            if head.count >= 4, head.suffix(4) == Data([0x0D, 0x0A, 0x0D, 0x0A]) { break }
        }
        return head
    }

    public static func fromDockyard(_ head: Data) -> Bool {
        for line in String(decoding: head, as: UTF8.self).components(separatedBy: "\r\n") {
            guard line.lowercased().hasPrefix("user-agent:") else { continue }
            return line.dropFirst("user-agent:".count).trimmingCharacters(in: .whitespaces).hasPrefix(AgentContract.userAgent)
        }
        return false
    }

    public static func stopped(_ message: String) -> Data {
        let body = (try? JSONSerialization.data(withJSONObject: ["message": message])) ?? Data()
        var reply = Data("HTTP/1.1 503 Service Unavailable\r\nContent-Type: application/json\r\nContent-Length: \(body.count)\r\nConnection: close\r\n\r\n".utf8)
        reply.append(body)
        return reply
    }
}
