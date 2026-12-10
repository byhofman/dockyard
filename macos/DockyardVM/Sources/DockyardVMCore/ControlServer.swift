import Foundation
#if canImport(Darwin)
import Darwin
#else
import Glibc
#endif

/// ~/.dockyard/run/vm.sock: VmControl.status, .start (after an idle stop), .stop and .stopToRestart with who asks for
/// them, and .recovery.
public final class ControlServer {
    let listener: Int32

    public init(path: String, status: @escaping () -> String, stop: @escaping (String) -> Void, start: @escaping () -> Void = {},
                stopToRestart: @escaping (String) -> Void = { _ in }, recovery: @escaping () -> String = { VmControl.noRecovery }) throws {
        try? FileManager.default.createDirectory(atPath: (path as NSString).deletingLastPathComponent, withIntermediateDirectories: true)
        listener = try Sockets.listenUnix(path: path)
        Sockets.acceptLoop(listener) { client in
            var lines = LineBuffer()
            var buffer = [UInt8](repeating: 0, count: 1024)
            let count = buffer.withUnsafeMutableBytes { Glue.read(client, $0.baseAddress, $0.count) }
            let command = (count > 0 ? lines.append(Data(buffer.prefix(count)) + Data([0x0A])).first ?? "" : "").trimmingCharacters(in: .whitespaces)
            for (word, act) in [(VmControl.stop, stop), (VmControl.stopToRestart, stopToRestart)] {
                guard let requester = ControlServer.requester(command, of: word) else { continue }
                _ = Sockets.writeAll(client, Data((VmControl.stopping + "\n").utf8))
                act(requester)
                close(client)
                return
            }
            switch command {
            case VmControl.status: _ = Sockets.writeAll(client, Data((status() + "\n").utf8))
            case VmControl.start:
                _ = Sockets.writeAll(client, Data((VmControl.starting + "\n").utf8))
                start()
            case VmControl.recovery: _ = Sockets.writeAll(client, Data((recovery() + "\n").utf8))
            default: _ = Sockets.writeAll(client, Data((VmControl.unknown + "\n").utf8))
            }
            close(client)
        }
    }

    /// Who a stop line names; an app from before stops said so is "an app that did not say who it is".
    public static func requester(_ command: String, of word: String) -> String? {
        if command == word { return "an app that did not say who it is" }
        guard command.hasPrefix(word + " ") else { return nil }
        let requester = command.dropFirst(word.count + 1).trimmingCharacters(in: .whitespaces)
        return requester.isEmpty ? "an app that did not say who it is" : requester
    }

    public func stop() { Sockets.stop(listener) }
}
