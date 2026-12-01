import DockyardVMCore
import Foundation

#if os(macOS)
import AppKit
import Virtualization

/// gvproxy for this run of the VM: it takes one guest for its lifetime, so each boot starts its own, and one left behind
/// by a helper that crashed is ended first.
final class GuestNetwork {
    let process: Process
    let attachment: VZFileHandleNetworkDeviceAttachment
    let sockets: [String]

    init(gvproxy: String, settings: VMSettings) throws {
        let run = (settings.controlSocket as NSString).deletingLastPathComponent
        let gvSocket = run + "/net.sock"
        let vmSocket = run + "/vm-net.sock"
        let configFile = run + "/gvproxy.yaml"
        let pidFile = run + "/gvproxy.pid"
        GuestNetwork.endPrevious(pidFile: pidFile)
        unlink(gvSocket)
        let logFile = (settings.consoleLog as NSString).deletingLastPathComponent + "/gvproxy.log"
        try (UserNetwork.config(socket: gvSocket, macAddress: settings.macAddress, logFile: logFile) + "pid-file: \(pidFile)\n")
            .write(toFile: configFile, atomically: true, encoding: .utf8)

        process = Process()
        process.executableURL = URL(fileURLWithPath: gvproxy)
        process.arguments = ["-config", configFile]
        try process.run()
        let until = Date().addingTimeInterval(10)
        while !FileManager.default.fileExists(atPath: gvSocket) {
            guard process.isRunning, Date() < until else {
                if process.isRunning { process.terminate() }
                throw NetworkError(description: "gvproxy did not open \(gvSocket) (see \(logFile))")
            }
            usleep(20_000)
        }
        let fd = try Sockets.connectUnixgram(local: vmSocket, remote: gvSocket)
        guard UserNetwork.handshake.withUnsafeBytes({ send(fd, $0.baseAddress, $0.count, 0) }) == UserNetwork.handshake.count else {
            let reason = String(cString: strerror(errno))
            close(fd)
            process.terminate()
            throw NetworkError(description: "the handshake with gvproxy failed: \(reason)")
        }
        attachment = VZFileHandleNetworkDeviceAttachment(fileHandle: FileHandle(fileDescriptor: fd, closeOnDealloc: true))
        sockets = [gvSocket, vmSocket]
    }

    func stop() {
        if process.isRunning { process.terminate() }
        sockets.forEach { unlink($0) }
    }

    static func endPrevious(pidFile: String) {
        guard let text = try? String(contentsOfFile: pidFile, encoding: .utf8),
              let pid = pid_t(text.trimmingCharacters(in: .whitespacesAndNewlines)), pid > 0 else { return }
        var path = [CChar](repeating: 0, count: 4096)
        guard proc_pidpath(pid, &path, UInt32(path.count)) > 0, String(cString: path).hasSuffix("/gvproxy") else { return }
        kill(pid, SIGTERM)
    }
}

#endif
