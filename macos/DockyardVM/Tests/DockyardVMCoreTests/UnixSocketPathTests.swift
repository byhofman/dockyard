import Foundation
import XCTest
@testable import DockyardVMCore
#if canImport(Darwin)
import Darwin
#else
import Glibc
#endif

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
