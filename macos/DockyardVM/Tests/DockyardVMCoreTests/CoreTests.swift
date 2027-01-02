import Foundation
import XCTest
@testable import DockyardVMCore

final class CoreTests: XCTestCase {
    func testDefaultsUseHalfTheMemoryCappedAt8GiB() {
        let small = VMSettings.defaults(home: "/Users/me", assets: "/app", cores: 8, physicalMemory: 8 * VMSettings.gib)
        XCTAssertEqual(small.memoryMiB, 4096)
        XCTAssertEqual(small.cpus, 8)
        let large = VMSettings.defaults(home: "/Users/me", assets: "/app", cores: 12, physicalMemory: 64 * VMSettings.gib)
        XCTAssertEqual(large.memoryMiB, 8192)
        XCTAssertEqual(large.dockerSocket, "/Users/me/.dockyard/docker.sock")
        XCTAssertEqual(large.shares["private_var_folders"], "/private/var/folders")
        XCTAssertTrue(large.commandLine.contains("console=hvc0"))
    }

    func testAnyInstallBootsAKernelThatResetsAfterAnOopsFromItsFirstInstruction() {
        var settings = VMSettings.defaults(home: "/Users/me", assets: "/app", cores: 4, physicalMemory: 16 * VMSettings.gib)
        XCTAssertTrue(settings.bootCommandLine.hasPrefix(settings.commandLine))
        for argument in ["oops=panic", "softlockup_panic=1", "panic=10"] {
            XCTAssertTrue(settings.bootCommandLine.split(separator: " ").contains(Substring(argument)), argument)
        }
        settings.commandLine = "console=hvc0 panic=0"
        XCTAssertEqual(settings.bootCommandLine, "console=hvc0 panic=0 oops=panic softlockup_panic=1")
    }

    func testSettingsRoundTrip() throws {
        let path = NSTemporaryDirectory() + "dockyard-vm-\(UUID().uuidString).json"
        let settings = VMSettings.defaults(home: "/Users/me", assets: "/app", cores: 4, physicalMemory: 16 * VMSettings.gib)
        try settings.save(path: path)
        XCTAssertEqual(try VMSettings.load(path: path), settings)
        try? FileManager.default.removeItem(atPath: path)
    }

    func testSettingsThatCannotBeReadAreNotTakenForMissing() throws {
        let path = NSTemporaryDirectory() + "dockyard-vm-\(UUID().uuidString).json"
        XCTAssertNil(try VMSettings.loadIfPresent(path: path))
        try Data("{ half".utf8).write(to: URL(fileURLWithPath: path))
        XCTAssertThrowsError(try VMSettings.loadIfPresent(path: path))
        try? FileManager.default.removeItem(atPath: path)
    }

    func testBalloonShrinksToUsagePlusHeadroom() {
        let policy = BalloonPolicy(maximumMiB: 8192)
        XCTAssertEqual(policy.target(currentMiB: 8192, availableKb: 7000 * 1024), 1192 + 1024)
    }

    func testBalloonNeverGoesBelowMinimum() {
        let policy = BalloonPolicy(maximumMiB: 8192)
        XCTAssertEqual(policy.target(currentMiB: 8192, availableKb: 8000 * 1024), 2048)
    }

    func testBalloonGrowsFastWhenGuestRunsLow() {
        let policy = BalloonPolicy(maximumMiB: 8192)
        XCTAssertEqual(policy.target(currentMiB: 2048, availableKb: 200 * 1024), 2048 + 568 + 1024)
    }

    func testBalloonGrowthIsCappedAtMaximum() {
        let policy = BalloonPolicy(maximumMiB: 4096)
        XCTAssertEqual(policy.target(currentMiB: 4000, availableKb: 100 * 1024), 4096)
    }

    func testBalloonIgnoresSmallChanges() {
        let policy = BalloonPolicy(maximumMiB: 8192)
        XCTAssertNil(policy.target(currentMiB: 2048, availableKb: 900 * 1024))
    }

    func testPortTableReconciles() {
        let a = PublishedPort(protocol: "tcp", hostIp: "0.0.0.0", port: 8080)
        let b = PublishedPort(protocol: "udp", hostIp: "0.0.0.0", port: 53)
        let c = PublishedPort(protocol: "tcp", hostIp: "127.0.0.1", port: 5432)
        let result = PortTable.reconcile(open: [a, b], desired: [a, c])
        XCTAssertEqual(result.open, [c])
        XCTAssertEqual(result.close, [b])
        XCTAssertEqual(c.forwardHeader, "tcp 5432\n")
    }

    func testControlMessagesMatchTheAgent() throws {
        let json = #"{"type":"ports","ports":[{"protocol":"tcp","hostIp":"0.0.0.0","port":80}]}"#
        let message = try JSONDecoder().decode(ControlMessage.self, from: Data(json.utf8))
        XCTAssertEqual(message.ports, [PublishedPort(protocol: "tcp", hostIp: "0.0.0.0", port: 80)])

        let memory = try JSONDecoder().decode(ControlMessage.self, from: Data(#"{"type":"memory","totalKb":10,"availableKb":5}"#.utf8))
        XCTAssertEqual(memory.availableKb, 5)

        XCTAssertEqual(String(decoding: ControlMessage.stop.line(), as: UTF8.self), "{\"type\":\"stop\"}\n")
        let clock = ControlMessage.clock(now: Date(timeIntervalSince1970: 2))
        XCTAssertEqual(clock.unixNs, 2_000_000_000)
    }

    func testIdleMessagesMatchTheAgent() throws {
        let memory = try JSONDecoder().decode(ControlMessage.self, from: Data(#"{"type":"memory","totalKb":10,"availableKb":5,"idleSeconds":300}"#.utf8))
        XCTAssertEqual(memory.idleSeconds, 300)
        let saver = ControlMessage.saver(IdleSettings(freeAfterSeconds: nil, stopAfterSeconds: 3600))
        XCTAssertEqual(String(decoding: saver.line(), as: UTF8.self), "{\"freeAfterSeconds\":0,\"type\":\"saver\"}\n")
    }

    func testIdleSettingsComeFromDockyardsSettingsFile() throws {
        XCTAssertEqual(IdleSettings.path(home: "/Users/me", environment: [:]), "/Users/me/.config/Dockyard/settings.json")
        XCTAssertEqual(IdleSettings.path(home: "/Users/me", environment: ["XDG_CONFIG_HOME": "/x"]), "/x/Dockyard/settings.json")

        let missing = IdleSettings.read(path: NSTemporaryDirectory() + "dy-none-\(UUID().uuidString).json")
        XCTAssertEqual(missing, IdleSettings(freeAfterSeconds: 300, stopAfterSeconds: nil))
        XCTAssertFalse(missing.stopDue(idleSeconds: 999_999))

        let path = NSTemporaryDirectory() + "dy-settings-\(UUID().uuidString).json"
        try Data(#"{"ContainerDomains": true, "FreeMemoryAfterMinutes": 0, "StopEngineAfterMinutes": 30}"#.utf8).write(to: URL(fileURLWithPath: path))
        defer { try? FileManager.default.removeItem(atPath: path) }
        let read = IdleSettings.read(path: path)
        XCTAssertEqual(read, IdleSettings(freeAfterSeconds: nil, stopAfterSeconds: 1800))
        XCTAssertFalse(read.stopDue(idleSeconds: nil))
        XCTAssertFalse(read.stopDue(idleSeconds: 1799))
        XCTAssertTrue(read.stopDue(idleSeconds: 1800))
    }

    func testDockyardsOwnAppsAreToldApartByUserAgent() {
        XCTAssertTrue(RequestHead.fromDockyard(Data("GET /_ping HTTP/1.0\r\nuser-agent: Dockyard\r\n\r\n".utf8)))
        XCTAssertFalse(RequestHead.fromDockyard(Data("HEAD /_ping HTTP/1.1\r\nUser-Agent: Docker-Client/28.5.1 (darwin)\r\n\r\n".utf8)))
        XCTAssertFalse(RequestHead.fromDockyard(Data("GET /_ping HTTP/1.0\r\n\r\n".utf8)))
    }

    func testLineBufferJoinsChunks() {
        var buffer = LineBuffer()
        XCTAssertEqual(buffer.append(Data("{\"a\"".utf8)), [])
        XCTAssertEqual(buffer.append(Data(":1}\n{\"b\":2}\n{".utf8)), ["{\"a\":1}", "{\"b\":2}"])
    }

    func testUdpFramesRoundTrip() {
        var stream = UdpFrame.encode(Data([1, 2, 3]))
        stream.append(UdpFrame.encode(Data()))
        stream.append(Data([0, 5, 9]))
        XCTAssertEqual(UdpFrame.decode(&stream), Data([1, 2, 3]))
        XCTAssertEqual(UdpFrame.decode(&stream), Data())
        XCTAssertNil(UdpFrame.decode(&stream))
        XCTAssertEqual(stream.count, 3)
    }

    func testGvproxyGetsNoForwardsAndAStaticLease() {
        let config = UserNetwork.config(socket: "/Users/me/.dockyard/run/net.sock", macAddress: "02:00:00:00:00:01", logFile: "/l/gvproxy.log")
        XCTAssertTrue(config.contains("  vfkit: unixgram:///Users/me/.dockyard/run/net.sock\n"))
        XCTAssertTrue(config.contains("    192.168.127.2: 02:00:00:00:00:01\n"))
        XCTAssertFalse(config.contains("forwards"))
        XCTAssertFalse(config.contains("dns:"))
        XCTAssertFalse(UserNetwork.config(socket: "/s", macAddress: nil, logFile: "/l").contains("dhcpStaticLeases"))
    }

    func testGvproxyNextToTheHelperWinsOverSetupsCopy() {
        let own = "/Applications/Dockyard.app/Contents/MacOS/gvproxy"
        let setup = "/Users/me/.dockyard/bin/gvproxy"
        XCTAssertEqual(UserNetwork.locate(helperDirectory: "/Applications/Dockyard.app/Contents/MacOS", home: "/Users/me", exists: { _ in true }), own)
        XCTAssertEqual(UserNetwork.locate(helperDirectory: "/Applications/Dockyard.app/Contents/MacOS", home: "/Users/me", exists: { $0 == setup }), setup)
        XCTAssertNil(UserNetwork.locate(helperDirectory: "/x", home: "/Users/me", exists: { _ in false }))
    }

    func testControlMessagesUseTheAgentsKeys() throws {
        let message = ControlMessage(type: ControlType.memory, ports: [PublishedPort(protocol: "tcp", hostIp: "0.0.0.0", port: 80)], totalKb: 1,
                                     availableKb: 1, unixNs: 1, freeAfterSeconds: 1, idleSeconds: 1)
        let object = try XCTUnwrap(JSONSerialization.jsonObject(with: message.line()) as? [String: Any])
        XCTAssertEqual(Set(object.keys), ControlKeys.message)
        let port = try XCTUnwrap((object["ports"] as? [[String: Any]])?.first)
        XCTAssertEqual(Set(port.keys), ControlKeys.publishedPort)
    }

    func testFramesAndHeadersAreTheAgents() {
        XCTAssertEqual(UdpFrame.encode(Data("abc".utf8)), Data(AgentContract.udpFrameOfAbc))
        XCTAssertEqual(PublishedPort(protocol: "tcp", hostIp: "0.0.0.0", port: 80).forwardHeader, AgentContract.forwardHeaderOfTcp80)
    }
}
