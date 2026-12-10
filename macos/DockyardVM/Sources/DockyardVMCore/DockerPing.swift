import Foundation
#if canImport(Darwin)
import Darwin
#else
import Glibc
#endif

/// The health check's ping of the docker daemon, through the agent. It says it is Dockyard's, so it never counts as use
/// that keeps the engine from being idle.
public enum DockerPing {
    public static var request: Data {
        Data("GET /_ping HTTP/1.0\r\nHost: docker\r\nUser-Agent: \(AgentContract.userAgent)\r\n\r\n".utf8)
    }

    /// Nil when the daemon answered 200 within `timeout`; the descriptor is the caller's to close.
    public static func problem(_ fd: Int32, timeout: TimeInterval) -> String? {
        var limit = timeval(tv_sec: Int(timeout), tv_usec: 0)
        setsockopt(fd, SOL_SOCKET, SO_RCVTIMEO, &limit, socklen_t(MemoryLayout<timeval>.size))
        setsockopt(fd, SOL_SOCKET, SO_SNDTIMEO, &limit, socklen_t(MemoryLayout<timeval>.size))
        guard Sockets.writeAll(fd, request) else { return "the docker daemon's socket did not take a ping" }
        var reply = Data()
        var buffer = [UInt8](repeating: 0, count: 256)
        while reply.count < 12 {
            let count = buffer.withUnsafeMutableBytes { Glue.read(fd, $0.baseAddress, $0.count) }
            if count == 0 { return "the docker daemon closed the connection without answering a ping" }
            if count < 0 { return "the docker daemon did not answer a ping within \(Int(timeout)) seconds" }
            reply.append(contentsOf: buffer.prefix(count))
        }
        let status = String(decoding: reply.prefix(12), as: UTF8.self)
        return status.hasSuffix(" 200") ? nil : "the docker daemon answered a ping with \(status)"
    }
}
