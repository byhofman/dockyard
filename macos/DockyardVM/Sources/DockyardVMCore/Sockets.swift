import Foundation
#if canImport(Darwin)
import Darwin
let streamType = SOCK_STREAM
let datagramType = SOCK_DGRAM
#else
import Glibc
let streamType = Int32(SOCK_STREAM.rawValue)
let datagramType = Int32(SOCK_DGRAM.rawValue)
#endif

@discardableResult
func check(_ result: Int32, _ operation: String) throws -> Int32 {
    if result < 0 { throw SocketError(operation: operation, code: errno) }
    return result
}

public enum Sockets {
    public static func listenUnix(path: String) throws -> Int32 {
        unlink(path)
        let fd = try check(socket(AF_UNIX, streamType, 0), "socket")
        do {
            try withUnixAddress(path) { try check(bind(fd, $0, $1), "bind \(path)") }
            chmod(path, 0o600)
            try check(listen(fd, 64), "listen")
        } catch {
            close(fd)
            throw error
        }
        return fd
    }

    public static func connectUnix(path: String) throws -> Int32 {
        let fd = try check(socket(AF_UNIX, streamType, 0), "socket")
        do {
            try withUnixAddress(path) { try check(connect(fd, $0, $1), "connect \(path)") }
        } catch {
            close(fd)
            throw error
        }
        return fd
    }

    /// A datagram socket bound to `local` and connected to `remote`, as Virtualization's file handle attachment needs:
    /// one Ethernet frame per datagram. The buffers are gvproxy's own sizes for the other end.
    public static func connectUnixgram(local: String, remote: String) throws -> Int32 {
        unlink(local)
        let fd = try check(socket(AF_UNIX, datagramType, 0), "socket")
        do {
            try withUnixAddress(local) { try check(bind(fd, $0, $1), "bind \(local)") }
            try withUnixAddress(remote) { try check(connect(fd, $0, $1), "connect \(remote)") }
        } catch {
            close(fd)
            throw error
        }
        var send: Int32 = 1024 * 1024
        var receive: Int32 = 4 * 1024 * 1024
        setsockopt(fd, SOL_SOCKET, SO_SNDBUF, &send, socklen_t(MemoryLayout<Int32>.size))
        setsockopt(fd, SOL_SOCKET, SO_RCVBUF, &receive, socklen_t(MemoryLayout<Int32>.size))
        return fd
    }

    static func withUnixAddress(_ path: String, _ body: (UnsafePointer<sockaddr>, socklen_t) throws -> Void) throws {
        var address = sockaddr_un()
        address.sun_family = sa_family_t(AF_UNIX)
        let bytes = Array(path.utf8)
        guard bytes.count < MemoryLayout.size(ofValue: address.sun_path) else {
            throw SocketError(operation: "socket path too long (\(bytes.count) bytes): \(path)", code: ENAMETOOLONG)
        }
        withUnsafeMutableBytes(of: &address.sun_path) { buffer in
            buffer.copyBytes(from: bytes)
            buffer[bytes.count] = 0
        }
        try withUnsafePointer(to: &address) {
            try $0.withMemoryRebound(to: sockaddr.self, capacity: 1) { try body($0, socklen_t(MemoryLayout<sockaddr_un>.size)) }
        }
    }

    /// An IPv6 host listens on IPv6 only, so it can sit next to the IPv4 listener for the same port.
    public static func listenInet(host: String, port: Int, datagram: Bool) throws -> Int32 {
        if host.contains(":") { return try listenInet6(host: host, port: port, datagram: datagram) }
        let fd = try check(socket(AF_INET, datagram ? datagramType : streamType, 0), "socket")
        var yes: Int32 = 1
        setsockopt(fd, SOL_SOCKET, SO_REUSEADDR, &yes, socklen_t(MemoryLayout<Int32>.size))
        var address = sockaddr_in()
        address.sin_family = sa_family_t(AF_INET)
        address.sin_port = UInt16(port).bigEndian
        guard inet_pton(AF_INET, host, &address.sin_addr) == 1 else {
            close(fd)
            throw SocketError(operation: "invalid address \(host)", code: EINVAL)
        }
        do {
            try withUnsafePointer(to: &address) {
                try $0.withMemoryRebound(to: sockaddr.self, capacity: 1) {
                    _ = try check(bind(fd, $0, socklen_t(MemoryLayout<sockaddr_in>.size)), "bind \(host):\(port)")
                }
            }
            if !datagram { try check(listen(fd, 128), "listen") }
        } catch {
            close(fd)
            throw error
        }
        return fd
    }

    static func listenInet6(host: String, port: Int, datagram: Bool) throws -> Int32 {
        let fd = try check(socket(AF_INET6, datagram ? datagramType : streamType, 0), "socket")
        var yes: Int32 = 1
        setsockopt(fd, SOL_SOCKET, SO_REUSEADDR, &yes, socklen_t(MemoryLayout<Int32>.size))
        setsockopt(fd, Int32(IPPROTO_IPV6), IPV6_V6ONLY, &yes, socklen_t(MemoryLayout<Int32>.size))
        var address = sockaddr_in6()
        address.sin6_family = sa_family_t(AF_INET6)
        address.sin6_port = UInt16(port).bigEndian
        guard inet_pton(AF_INET6, host, &address.sin6_addr) == 1 else {
            close(fd)
            throw SocketError(operation: "invalid address \(host)", code: EINVAL)
        }
        do {
            try withUnsafePointer(to: &address) {
                try $0.withMemoryRebound(to: sockaddr.self, capacity: 1) {
                    _ = try check(bind(fd, $0, socklen_t(MemoryLayout<sockaddr_in6>.size)), "bind [\(host)]:\(port)")
                }
            }
            if !datagram { try check(listen(fd, 128), "listen") }
        } catch {
            close(fd)
            throw error
        }
        return fd
    }

    public static func connectLoopback(port: Int) -> Int32? {
        connectV4Loopback(port: port) ?? connectV6Loopback(port: port)
    }

    static func connectV4Loopback(port: Int) -> Int32? {
        let fd = socket(AF_INET, streamType, 0)
        guard fd >= 0 else { return nil }
        var address = sockaddr_in()
        address.sin_family = sa_family_t(AF_INET)
        address.sin_port = UInt16(port).bigEndian
        inet_pton(AF_INET, "127.0.0.1", &address.sin_addr)
        let result = withUnsafePointer(to: &address) {
            $0.withMemoryRebound(to: sockaddr.self, capacity: 1) { connect(fd, $0, socklen_t(MemoryLayout<sockaddr_in>.size)) }
        }
        if result == 0 { return fd }
        close(fd)
        return nil
    }

    static func connectV6Loopback(port: Int) -> Int32? {
        let fd = socket(AF_INET6, streamType, 0)
        guard fd >= 0 else { return nil }
        var address = sockaddr_in6()
        address.sin6_family = sa_family_t(AF_INET6)
        address.sin6_port = UInt16(port).bigEndian
        inet_pton(AF_INET6, "::1", &address.sin6_addr)
        let result = withUnsafePointer(to: &address) {
            $0.withMemoryRebound(to: sockaddr.self, capacity: 1) { connect(fd, $0, socklen_t(MemoryLayout<sockaddr_in6>.size)) }
        }
        if result == 0 { return fd }
        close(fd)
        return nil
    }

    /// Accepts on a background thread until the listener is shut down.
    public static func acceptLoop(_ listener: Int32, _ handle: @escaping (Int32) -> Void) {
        Thread.detachNewThread {
            while true {
                let client = accept(listener, nil, nil)
                if client >= 0 {
                    handle(client)
                } else if errno != EINTR {
                    return
                }
            }
        }
    }

    public static func stop(_ listener: Int32) {
        shutdown(listener, Int32(SHUT_RDWR))
        close(listener)
    }

    public static func writeAll(_ fd: Int32, _ data: Data) -> Bool {
        data.withUnsafeBytes { buffer in
            var offset = 0
            while offset < buffer.count {
                let written = write(fd, buffer.baseAddress! + offset, buffer.count - offset)
                if written <= 0 { return false }
                offset += written
            }
            return true
        }
    }

    /// Copies both ways; an end-of-stream on one side is passed on as a half-close, both close when both directions end.
    public static func pump(_ a: Int32, _ b: Int32, done: (() -> Void)? = nil) {
        let group = DispatchGroup()
        for (from, to) in [(a, b), (b, a)] {
            group.enter()
            Thread.detachNewThread {
                copy(from: from, to: to)
                group.leave()
            }
        }
        group.notify(queue: .global()) {
            close(a)
            close(b)
            done?()
        }
    }

    static func copy(from: Int32, to: Int32) {
        var buffer = [UInt8](repeating: 0, count: 64 * 1024)
        loop: while true {
            let count = buffer.withUnsafeMutableBytes { read(from, $0.baseAddress, $0.count) }
            if count <= 0 { break }
            var offset = 0
            while offset < count {
                let written = buffer.withUnsafeBytes { write(to, $0.baseAddress! + offset, count - offset) }
                if written <= 0 { break loop }
                offset += written
            }
        }
        shutdown(to, Int32(SHUT_WR))
    }
}

