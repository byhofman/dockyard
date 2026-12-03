import Foundation
#if canImport(Darwin)
import Darwin
#else
import Glibc
#endif

/// ~/.dockyard/run/vm.sock: VmControl.status, .start (after an idle stop) and .stop for setup.
public final class ControlServer {
    let listener: Int32

    public init(path: String, status: @escaping () -> String, stop: @escaping () -> Void, start: @escaping () -> Void = {}) throws {
        try? FileManager.default.createDirectory(atPath: (path as NSString).deletingLastPathComponent, withIntermediateDirectories: true)
        listener = try Sockets.listenUnix(path: path)
        Sockets.acceptLoop(listener) { client in
            var lines = LineBuffer()
            var buffer = [UInt8](repeating: 0, count: 1024)
            let count = buffer.withUnsafeMutableBytes { Glue.read(client, $0.baseAddress, $0.count) }
            let command = count > 0 ? lines.append(Data(buffer.prefix(count)) + Data([0x0A])).first ?? "" : ""
            switch command.trimmingCharacters(in: .whitespaces) {
            case VmControl.status: _ = Sockets.writeAll(client, Data((status() + "\n").utf8))
            case VmControl.stop:
                _ = Sockets.writeAll(client, Data((VmControl.stopping + "\n").utf8))
                stop()
            case VmControl.start:
                _ = Sockets.writeAll(client, Data((VmControl.starting + "\n").utf8))
                start()
            default: _ = Sockets.writeAll(client, Data((VmControl.unknown + "\n").utf8))
            }
            close(client)
        }
    }

    public func stop() { Sockets.stop(listener) }
}
