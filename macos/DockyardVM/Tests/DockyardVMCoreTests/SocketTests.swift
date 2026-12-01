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

func readAll(_ fd: Int32) -> Data {
    var data = Data()
    var buffer = [UInt8](repeating: 0, count: 4096)
    while true {
        let n = buffer.withUnsafeMutableBytes { Glue.read(fd, $0.baseAddress, $0.count) }
        if n <= 0 { break }
        data.append(contentsOf: buffer.prefix(n))
    }
    return data
}

func readLine(_ fd: Int32) -> String {
    var bytes: [UInt8] = []
    var one: UInt8 = 0
    while Glue.read(fd, &one, 1) == 1, one != 0x0A { bytes.append(one) }
    return String(decoding: bytes, as: UTF8.self)
}

/// Echo: reads until the client half-closes, then answers with everything it got.
func echo(_ fd: Int32) {
    let data = readAll(fd)
    _ = Sockets.writeAll(fd, data)
    close(fd)
}

final class SocketTests: XCTestCase {
    func testDockerSocketForwardsAndKeepsReplyAfterHalfClose() throws {
        let path = NSTemporaryDirectory() + "dy-\(UUID().uuidString.prefix(8)).sock"
        let server = try DockerSocketServer(path: path, connector: FakeGuest { port, fd in
            XCTAssertEqual(port, VsockPort.docker)
            echo(fd)
        }.connector)
        defer { server.stop(); unlink(path) }

        let client = try Sockets.connectUnix(path: path)
        XCTAssertTrue(Sockets.writeAll(client, Data("GET /_ping HTTP/1.0\r\n\r\n".utf8)))
        shutdown(client, Int32(SHUT_WR))
        XCTAssertEqual(String(decoding: readAll(client), as: UTF8.self), "GET /_ping HTTP/1.0\r\n\r\n")
        close(client)
    }

    func testADockerCommandWakesTheEngineAndItsRequestArrivesWhole() throws {
        let path = NSTemporaryDirectory() + "dy-\(UUID().uuidString.prefix(8)).sock"
        let woken = expectation(description: "woken")
        var gate: WakeGate!
        gate = WakeGate(asleep: true) { done in
            woken.fulfill()
            gate.asleep = false
            done(nil)
        }
        let server = try DockerSocketServer(path: path, gate: gate, connector: FakeGuest { _, fd in echo(fd) }.connector)
        defer { server.stop(); unlink(path) }

        let request = "HEAD /_ping HTTP/1.1\r\nUser-Agent: Docker-Client/28.5.1 (darwin)\r\n\r\nbody"
        let client = try Sockets.connectUnix(path: path)
        XCTAssertTrue(Sockets.writeAll(client, Data(request.utf8)))
        shutdown(client, Int32(SHUT_WR))
        XCTAssertEqual(String(decoding: readAll(client), as: UTF8.self), request)
        close(client)
        wait(for: [woken], timeout: 5)
        XCTAssertFalse(gate.asleep)
    }

    func testDockyardsOwnAppsAreToldTheEngineIsStoppedWithoutWakingIt() throws {
        let path = NSTemporaryDirectory() + "dy-\(UUID().uuidString.prefix(8)).sock"
        let gate = WakeGate(asleep: true) { _ in XCTFail("woken by Dockyard's own app") }
        let server = try DockerSocketServer(path: path, gate: gate, connector: FakeGuest { _, fd in
            XCTFail("reached the guest")
            close(fd)
        }.connector)
        defer { server.stop(); unlink(path) }

        let client = try Sockets.connectUnix(path: path)
        XCTAssertTrue(Sockets.writeAll(client, Data("GET /_ping HTTP/1.0\r\nUser-Agent: Dockyard\r\n\r\n".utf8)))
        let reply = String(decoding: readAll(client), as: UTF8.self)
        close(client)
        XCTAssertTrue(reply.hasPrefix("HTTP/1.1 503 "))
        XCTAssertTrue(reply.contains("stopped after being idle"))
        XCTAssertTrue(gate.asleep)
    }

    func testTheControlSocketAnswersEachWordOfTheContract() throws {
        let path = NSTemporaryDirectory() + "dy-\(UUID().uuidString.prefix(8)).sock"
        let stopped = expectation(description: "stop")
        let started = expectation(description: "start")
        let server = try ControlServer(path: path, status: { "{\"state\":\"running\"}" },
                                       stop: { stopped.fulfill() }, start: { started.fulfill() })
        defer { server.stop(); unlink(path) }

        func send(_ line: String) throws -> String {
            let client = try Sockets.connectUnix(path: path)
            defer { close(client) }
            XCTAssertTrue(Sockets.writeAll(client, Data((line + "\n").utf8)))
            return readLine(client)
        }
        XCTAssertEqual(try send(VmControl.status), "{\"state\":\"running\"}")
        XCTAssertEqual(try send(VmControl.stop), VmControl.stopping)
        XCTAssertEqual(try send(VmControl.start), VmControl.starting)
        XCTAssertEqual(try send("reboot"), VmControl.unknown)
        wait(for: [stopped, started], timeout: 5)
    }

    func testTcpPortIsForwardedWithHeader() throws {
        let headers = Headers()
        let forwarder = PortForwarder(connector: FakeGuest { port, fd in
            XCTAssertEqual(port, VsockPort.forward)
            headers.append(readLine(fd))
            echo(fd)
        }.connector, log: { _ in })
        let port = 40000 + Int.random(in: 0..<20000)
        forwarder.apply([PublishedPort(protocol: "tcp", hostIp: "127.0.0.1", port: port)])
        defer { forwarder.stopAll() }
        XCTAssertEqual(forwarder.open.count, 1)

        let client = socket(AF_INET, Int32(streamType), 0)
        var address = sockaddr_in()
        address.sin_family = sa_family_t(AF_INET)
        address.sin_port = UInt16(port).bigEndian
        inet_pton(AF_INET, "127.0.0.1", &address.sin_addr)
        let connected = withUnsafePointer(to: &address) {
            $0.withMemoryRebound(to: sockaddr.self, capacity: 1) { connect(client, $0, socklen_t(MemoryLayout<sockaddr_in>.size)) }
        }
        XCTAssertEqual(connected, 0)
        XCTAssertTrue(Sockets.writeAll(client, Data("hello".utf8)))
        shutdown(client, Int32(SHUT_WR))
        XCTAssertEqual(String(decoding: readAll(client), as: UTF8.self), "hello")
        close(client)
        XCTAssertEqual(headers.values, ["tcp \(port)"])

        forwarder.apply([])
        XCTAssertTrue(forwarder.open.isEmpty)
    }

    /// Connects to [::1]:port and returns what an echo answers to "hello", or nil when nothing listens there.
    func echoOverIPv6Loopback(_ port: Int) -> String? {
        let client = socket(AF_INET6, Int32(streamType), 0)
        defer { close(client) }
        var address = sockaddr_in6()
        address.sin6_family = sa_family_t(AF_INET6)
        address.sin6_port = UInt16(port).bigEndian
        inet_pton(AF_INET6, "::1", &address.sin6_addr)
        let connected = withUnsafePointer(to: &address) {
            $0.withMemoryRebound(to: sockaddr.self, capacity: 1) { connect(client, $0, socklen_t(MemoryLayout<sockaddr_in6>.size)) }
        }
        guard connected == 0, Sockets.writeAll(client, Data("hello".utf8)) else { return nil }
        shutdown(client, Int32(SHUT_WR))
        return String(decoding: readAll(client), as: UTF8.self)
    }

    func testAPublishedPortAnswersOnIPv6LoopbackToo() throws {
        let forwarder = PortForwarder(connector: FakeGuest { _, fd in
            _ = readLine(fd)
            echo(fd)
        }.connector, log: { _ in })
        defer { forwarder.stopAll() }
        for hostIp in ["127.0.0.1", "0.0.0.0"] {
            let port = 40000 + Int.random(in: 0..<20000)
            forwarder.apply([PublishedPort(protocol: "tcp", hostIp: hostIp, port: port)])
            XCTAssertEqual(echoOverIPv6Loopback(port), "hello", "published on \(hostIp)")
        }
    }

    func testIPv6LoopbackHeldByAnotherProgramLeavesTheIPv4ForwardInPlace() throws {
        let port = 40000 + Int.random(in: 0..<20000)
        let other = try Sockets.listenInet(host: "::1", port: port, datagram: false)
        defer { Sockets.stop(other) }
        var logged: [String] = []
        let forwarder = PortForwarder(connector: FakeGuest { _, fd in close(fd) }.connector, log: { logged.append($0) })
        defer { forwarder.stopAll() }

        forwarder.apply([PublishedPort(protocol: "tcp", hostIp: "127.0.0.1", port: port)])

        XCTAssertEqual(forwarder.open.count, 1)
        XCTAssertTrue(logged.contains { $0.contains("[::1]") }, "\(logged)")
    }

    func testControlClientReceivesPortsAndSendsStop() throws {
        let received = expectation(description: "ports")
        let stopped = expectation(description: "stop")
        let client = ControlClient(connector: FakeGuest { port, fd in
            XCTAssertEqual(port, VsockPort.control)
            _ = Sockets.writeAll(fd, Data("{\"type\":\"ports\",\"ports\":[{\"protocol\":\"tcp\",\"hostIp\":\"0.0.0.0\",\"port\":8080}]}\n".utf8))
            if readLine(fd) == "{\"type\":\"stop\"}" { stopped.fulfill() }
            close(fd)
        }.connector, log: { _ in }) { message in
            if message.type == "ports", message.ports?.first?.port == 8080 { received.fulfill() }
        }
        client.start()
        wait(for: [received], timeout: 5)
        client.send(.stop)
        wait(for: [stopped], timeout: 5)
        client.stop()
    }

    func testAControlLineThatCannotBeReadIsLoggedOnceAndTheNextOneArrives() throws {
        let received = expectation(description: "memory")
        let logged = Headers()
        let client = ControlClient(connector: FakeGuest { _, fd in
            let lines = [
                "{\"type\":\"ports\",\"ports\":\"not a list\"}",
                "{\"type\":\"ports\",\"ports\":42}",
                "not json",
                "{\"type\":\"memory\",\"totalKb\":1024}",
            ]
            _ = Sockets.writeAll(fd, Data((lines.joined(separator: "\n") + "\n").utf8))
            _ = readLine(fd)
            close(fd)
        }.connector, log: logged.append) { message in
            if message.type == ControlType.memory { received.fulfill() }
        }
        client.start()
        wait(for: [received], timeout: 5)
        client.stop()

        XCTAssertEqual(logged.values.count, 2, "\(logged.values)")
        XCTAssertTrue(logged.values[0].hasPrefix("control: cannot read a ports message from the agent, dropped: "), logged.values[0])
        XCTAssertTrue(logged.values[1].hasPrefix("control: cannot read a malformed message from the agent, dropped: "), logged.values[1])
    }
}

final class Headers {
    let lock = NSLock()
    var values: [String] = []
    func append(_ value: String) { lock.lock(); values.append(value); lock.unlock() }
}

final class HostDialTests: XCTestCase {
    func testHostDialConnectsThePortTheGuestAsksFor() throws {
        var guest: [Int32] = [0, 0]
        var service: [Int32] = [0, 0]
        XCTAssertEqual(socketpair(AF_UNIX, streamType, 0, &guest), 0)
        XCTAssertEqual(socketpair(AF_UNIX, streamType, 0, &service), 0)
        let asked = expectation(description: "dialed")
        HostDial.serve(guest[1]) { port in
            XCTAssertEqual(port, 5173)
            asked.fulfill()
            return service[1]
        }
        XCTAssertTrue(Sockets.writeAll(guest[0], Data("tcp 5173\nhello".utf8)))
        wait(for: [asked], timeout: 5)
        var bytes = [UInt8](repeating: 0, count: 5)
        var total = 0
        while total < 5 {
            let n = bytes.withUnsafeMutableBytes { read(service[0], $0.baseAddress! + total, 5 - total) }
            if n <= 0 { break }
            total += n
        }
        XCTAssertEqual(String(decoding: bytes, as: UTF8.self), "hello")
        close(guest[0])
        close(service[0])
    }

    func testHostDialClosesOnANonsenseHeaderOrARefusedPortWithoutDialing() throws {
        for header in ["udp 53\n", "tcp 0\n", "tcp 99999\n", "tcp 80 extra\n", "/etc/passwd\n", "tcp 2375\n", "tcp 2384\n", "tcp 15353\n"] {
            var guest: [Int32] = [0, 0]
            XCTAssertEqual(socketpair(AF_UNIX, streamType, 0, &guest), 0)
            HostDial.serve(guest[1]) { _ in
                XCTFail("dialed for \(header)")
                return nil
            }
            XCTAssertTrue(Sockets.writeAll(guest[0], Data(header.utf8)))
            var byte: UInt8 = 0
            XCTAssertEqual(read(guest[0], &byte, 1), 0)
            close(guest[0])
        }
    }
}

final class UdpSessionTests: XCTestCase {
    func testAQuietSenderOrElseTheQuietestMakesWayForANewOne() {
        let sessions = UdpSessions(listener: -1, port: PublishedPort(protocol: "udp", hostIp: "0.0.0.0", port: 5353),
                                   connector: { _, _ in }, limit: 2, idle: 60)
        let now = Date()
        sessions.streams = [Data([1]): 11, Data([2]): 12]
        sessions.lastSeen = [Data([1]): now.addingTimeInterval(-10), Data([2]): now.addingTimeInterval(-5)]
        XCTAssertEqual(sessions.makeRoom(now: now), [11])
        XCTAssertEqual(sessions.makeRoom(now: now), [])

        sessions.streams[Data([3])] = 13
        sessions.lastSeen[Data([3])] = now.addingTimeInterval(-120)
        XCTAssertEqual(sessions.makeRoom(now: now), [13])
        XCTAssertEqual(Array(sessions.streams.keys), [Data([2])])
    }
}

final class UnixSocketPathTests: XCTestCase {
    let tooLong = NSTemporaryDirectory() + String(repeating: "d", count: 200) + ".sock"

    func assertTooLong(_ open: () throws -> Int32) {
        XCTAssertThrowsError(try open()) { error in
            XCTAssertEqual((error as? SocketError)?.code, ENAMETOOLONG)
        }
    }

    func testEveryUnixSocketRefusesAPathThatDoesNotFitInsteadOfTrapping() {
        assertTooLong { try Sockets.connectUnix(path: tooLong) }
        assertTooLong { try Sockets.listenUnix(path: tooLong) }
        assertTooLong { try Sockets.connectUnixgram(local: tooLong, remote: tooLong) }
    }

    func testTheLongestPathThatFitsConnects() throws {
        let fits = MemoryLayout.size(ofValue: sockaddr_un().sun_path) - 1
        let directory = NSTemporaryDirectory() + "u" + String(UUID().uuidString.prefix(8))
        try FileManager.default.createDirectory(atPath: directory, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(atPath: directory) }
        let path = directory + "/" + String(repeating: "s", count: fits - directory.utf8.count - 1)
        XCTAssertEqual(path.utf8.count, fits)
        let listener = try Sockets.listenUnix(path: path)
        defer { Sockets.stop(listener) }
        let client = try Sockets.connectUnix(path: path)
        close(client)
        assertTooLong { try Sockets.connectUnix(path: path + "s") }
    }
}
