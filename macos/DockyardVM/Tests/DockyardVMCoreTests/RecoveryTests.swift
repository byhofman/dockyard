import Foundation
import XCTest
@testable import DockyardVMCore
#if canImport(Darwin)
import Darwin
#else
import Glibc
#endif

final class RecoveryTests: XCTestCase {
    let start = Date(timeIntervalSince1970: 1_765_000_000)

    func testConsoleLogsOfEarlierRunsAreKeptAndCut() throws {
        let dir = NSTemporaryDirectory() + "dy-console-\(UUID().uuidString.prefix(8))"
        try FileManager.default.createDirectory(atPath: dir, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(atPath: dir) }
        let path = dir + "/vm-console.log"
        XCTAssertEqual(ConsoleLogs.numbered(path, 2), dir + "/vm-console.2.log")
        for run in 1...4 {
            ConsoleLogs.rotate(path, keep: 3, maxBytes: 8)
            try "run \(run) oops".write(toFile: path, atomically: true, encoding: .utf8)
        }
        try FileManager.default.setAttributes([.modificationDate: start], ofItemAtPath: path)
        ConsoleLogs.rotate(path, keep: 3, maxBytes: 8)
        XCTAssertFalse(FileManager.default.fileExists(atPath: path))
        XCTAssertEqual(try FileManager.default.attributesOfItem(atPath: dir + "/vm-console.1.log")[.modificationDate] as? Date, start)
        XCTAssertEqual(try String(contentsOfFile: dir + "/vm-console.1.log", encoding: .utf8), String("run 4 oops".suffix(8)))
        XCTAssertEqual(try String(contentsOfFile: dir + "/vm-console.2.log", encoding: .utf8), String("run 3 oops".suffix(8)))
        XCTAssertFalse(FileManager.default.fileExists(atPath: dir + "/vm-console.3.log"))
    }

    func testAPanicInTheConsoleLogIsFoundOnceWhereverItStarts() throws {
        let path = NSTemporaryDirectory() + "dy-panic-\(UUID().uuidString.prefix(8)).log"
        defer { try? FileManager.default.removeItem(atPath: path) }
        try "[    1.0] booting\n".write(toFile: path, atomically: true, encoding: .utf8)
        let first = ConsoleLogs.panic(in: path, from: 0)
        XCTAssertNil(first.line)
        let handle = try XCTUnwrap(FileHandle(forWritingAtPath: path))
        try handle.seekToEnd()
        handle.write(Data("[   28.2] Kernel panic - not syncing: sysrq triggered crash\r\n[   28.3] Rebooting in 10 seconds..\n".utf8))
        try handle.close()
        let second = ConsoleLogs.panic(in: path, from: first.next)
        XCTAssertEqual(second.line, "Kernel panic - not syncing: sysrq triggered crash")
        XCTAssertNil(ConsoleLogs.panic(in: path, from: second.next).line)
    }

    func testOneMissedCheckIsNoVerdictAndTwoMinutesOfThemRestart() {
        var health = EngineHealth()
        XCTAssertEqual(health.check(problem: nil, now: start), .healthy)
        XCTAssertEqual(health.check(problem: "no ping", now: start), .failing("no ping"))
        XCTAssertEqual(health.check(problem: nil, now: start + 15), .recovered)
        XCTAssertFalse(health.unhealthy)
        _ = health.check(problem: "no ping", now: start + 30)
        XCTAssertEqual(health.check(problem: "no ping", now: start + 45), .unhealthy("no ping"))
        XCTAssertTrue(health.unhealthy)
        XCTAssertEqual(health.check(problem: "no ping", now: start + 150), .restart("not answering for 120 seconds: no ping"))
    }

    func testTheTimeAMacSleptDoesNotCountAgainstABoot() {
        XCTAssertEqual(BootHealth.countedFrom(bootedAt: start, lastCheck: start + 15, now: start + 30), start)
        XCTAssertEqual(BootHealth.countedFrom(bootedAt: start, lastCheck: nil, now: start + 15), start)
        XCTAssertEqual(BootHealth.countedFrom(bootedAt: start, lastCheck: start + 15, now: start + 615), start + 600)
        XCTAssertEqual(BootHealth.countedFrom(bootedAt: start + 614, lastCheck: start + 15, now: start + 615), start + 614)
    }

    func testABootThatNeverReachesTheAgentIsReportedAndThenRestarted() {
        XCTAssertEqual(BootHealth.check(bootedAt: start, now: start + 89), .booting)
        XCTAssertEqual(BootHealth.check(bootedAt: start, now: start + 90), .late("did not answer within 90 seconds of booting"))
        XCTAssertEqual(BootHealth.check(bootedAt: start, now: start + 180), .restart("it did not answer within 180 seconds of booting"))
    }

    func testAnEngineStartedByHandThatHangsWhileBootingIsStartedAgain() {
        var recovery = EngineRecovery(time: { _ in "09:00" })
        recovery.clear()
        recovery.unhealthy("did not answer within 90 seconds of booting", since: start)
        XCTAssertTrue(recovery.wire.hasPrefix(VmControl.recoveryUnhealthy + " "))
        XCTAssertEqual(recovery.lost("it did not answer within 180 seconds of booting", at: start + 180), 0)
        XCTAssertTrue(recovery.isStarting)
        recovery.started()
        XCTAssertEqual(recovery.state, .restarted)
    }

    func testAnAgentThatStaysSilentIsAProblem() {
        XCTAssertNil(EngineHealth.silence(lastHeard: start, now: start + 10))
        XCTAssertEqual(EngineHealth.silence(lastHeard: start, now: start + 50), "the agent in the VM has sent nothing for 50 seconds")
    }

    func testALostEngineStartsAtOnceThenBacksOffThenGivesUp() {
        var recovery = EngineRecovery(time: { _ in "22:34" })
        XCTAssertEqual(recovery.wire, VmControl.noRecovery)
        XCTAssertEqual(recovery.lost("kernel panic", at: start), 0)
        XCTAssertTrue(recovery.wire.hasPrefix(VmControl.recoveryStarting + " "))
        XCTAssertEqual(recovery.lost("no answer", at: start + 90), EngineRecovery.backoff[0])
        XCTAssertEqual(recovery.lost("no answer", at: start + 200), EngineRecovery.backoff[1])
        XCTAssertNil(recovery.lost("no answer", at: start + 400))
        XCTAssertEqual(recovery.state, .gaveUp)
        XCTAssertTrue(recovery.wire.hasPrefix(VmControl.recoveryGaveUp + " "))
    }

    func testAnEngineThatComesBackSaysWhenAndWhyItWasLost() {
        var recovery = EngineRecovery(time: { _ in "22:34" })
        _ = recovery.lost("kernel panic", at: start)
        recovery.started()
        XCTAssertEqual(recovery.wire, "\(VmControl.recoveryRestarted) The Linux engine stopped without being asked at 22:34 (kernel panic); Dockyard started it again")
        recovery.clear()
        XCTAssertEqual(recovery.wire, VmControl.noRecovery)
    }

    func testAnEngineLostOverAndOverStaysStopped() {
        var recovery = EngineRecovery(time: { _ in "22:34" })
        for n in 0..<EngineRecovery.inWindow {
            XCTAssertEqual(recovery.lost("panic", at: start + Double(n * 60)), 0)
            recovery.started()
        }
        XCTAssertNil(recovery.lost("panic", at: start + 600))
        XCTAssertTrue(recovery.text.contains("lost 6 times in 30 minutes"))
    }

    func testUnhealthyClearsWhenTheEngineAnswersAgain() {
        var recovery = EngineRecovery(time: { _ in "09:00" })
        recovery.unhealthy("no ping", since: start)
        XCTAssertTrue(recovery.wire.hasPrefix(VmControl.recoveryUnhealthy + " The Linux engine has not answered since 09:00"))
        recovery.answers()
        XCTAssertNil(recovery.state)
    }

    func testThePingAsksAsDockyardAndReadsTheStatus() throws {
        func answer(_ reply: String?) throws -> (String, String?) {
            var fds: [Int32] = [0, 0]
            XCTAssertEqual(socketpair(AF_UNIX, streamType, 0, &fds), 0)
            defer { close(fds[0]); close(fds[1]) }
            let guest = fds[1]
            let request = Headers()
            let thread = Thread {
                request.append(readLine(guest))
                if let reply { _ = Sockets.writeAll(guest, Data(reply.utf8)) }
            }
            thread.start()
            let problem = DockerPing.problem(fds[0], timeout: 1)
            return (request.values.first ?? "", problem)
        }
        let ok = try answer("HTTP/1.1 200 OK\r\n\r\nOK")
        XCTAssertEqual(ok.0, "GET /_ping HTTP/1.0\r")
        XCTAssertNil(ok.1)
        XCTAssertEqual(try answer("HTTP/1.1 500 Internal Server Error\r\n\r\n").1, "the docker daemon answered a ping with HTTP/1.1 500")
        XCTAssertEqual(try answer(nil).1, "the docker daemon did not answer a ping within 1 seconds")
        XCTAssertTrue(String(decoding: DockerPing.request, as: UTF8.self).contains("User-Agent: \(AgentContract.userAgent)\r\n"))
    }

    func testAStopSaysWhoAsked() {
        XCTAssertEqual(ControlServer.requester(VmControl.stop + " tray: Stop clicked", of: VmControl.stop), "tray: Stop clicked")
        XCTAssertEqual(ControlServer.requester(VmControl.stopToRestart + " cli: update", of: VmControl.stopToRestart), "cli: update")
        XCTAssertNil(ControlServer.requester(VmControl.stopToRestart + " cli: update", of: VmControl.stop))
        XCTAssertNil(ControlServer.requester(VmControl.status, of: VmControl.stop))
    }
}
