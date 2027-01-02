import DockyardVMCore
import Foundation

#if os(macOS)
import AppKit
import Virtualization

// dockyard-host prepare --assets <dir> [--config <path>]   settings, root image clone, data disk
// dockyard-host run [--config <path>]                       boots the VM in the foreground until SIGTERM or a stop on vm.sock

// $HOME first, like the .NET app that starts this helper: the two must agree on where ~/.dockyard is.
let home = ProcessInfo.processInfo.environment["HOME"].flatMap { $0.isEmpty ? nil : $0 } ?? FileManager.default.homeDirectoryForCurrentUser.path
let arguments = CommandLine.arguments
func option(_ name: String) -> String? {
    guard let index = arguments.firstIndex(of: name), index + 1 < arguments.count else { return nil }
    return arguments[index + 1]
}
let configPath = option("--config") ?? home + "/.dockyard/vm.json"

let logTime: ISO8601DateFormatter = {
    let format = ISO8601DateFormatter()
    format.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
    return format
}()

func log(_ line: String) {
    FileHandle.standardError.write(Data("\(logTime.string(from: Date())) dockyard-host: \(line)\n".utf8))
}

/// Who sent the last SIGTERM or SIGINT, noted by the handler below before a short-lived sender such as kill can exit;
/// read on the main queue once the dispatch source fires. proc_pidpath and proc_pidinfo are plain system calls, and the
/// buffers are allocated beforehand, so the handler stays async-signal-safe.
nonisolated(unsafe) var signalSender: pid_t = 0
nonisolated(unsafe) var signalSenderParent: pid_t = 0
let pathSize = Int(MAXPATHLEN) * 4
nonisolated(unsafe) let signalSenderPath = UnsafeMutablePointer<CChar>.allocate(capacity: pathSize)
nonisolated(unsafe) let signalParentPath = UnsafeMutablePointer<CChar>.allocate(capacity: pathSize)
nonisolated(unsafe) let signalSenderInfo = UnsafeMutablePointer<proc_bsdinfo>.allocate(capacity: 1)

func noteSender(_ pid: pid_t) {
    signalSender = pid
    signalSenderPath[0] = 0
    signalParentPath[0] = 0
    signalSenderParent = 0
    guard pid > 1 else { return }
    _ = proc_pidpath(pid, signalSenderPath, UInt32(pathSize))
    if proc_pidinfo(pid, PROC_PIDTBSDINFO, 0, signalSenderInfo, Int32(MemoryLayout<proc_bsdinfo>.size)) == Int32(MemoryLayout<proc_bsdinfo>.size) {
        signalSenderParent = pid_t(signalSenderInfo.pointee.pbi_ppid)
        _ = proc_pidpath(signalSenderParent, signalParentPath, UInt32(pathSize))
    }
}

/// launchd sends it for a logout, a shutdown, or launchctl bootout or kickstart -k; anything else is named with its parent.
func describeSender(_ signal: Int32) -> (text: String, fromLaunchd: Bool) {
    let name = signal == SIGTERM ? "SIGTERM" : "SIGINT"
    let pid = signalSender
    if pid == 1 { return ("\(name) from launchd (a logout or shutdown, or launchctl bootout or kickstart -k)", true) }
    guard pid > 0 else { return ("\(name) from an unknown process", false) }
    let path = signalSenderPath[0] != 0 ? String(cString: signalSenderPath) : "a process that had already exited"
    let ppid = signalSenderParent
    let parent = ppid > 0 ? ", started by \(signalParentPath[0] != 0 ? String(cString: signalParentPath) : "an unknown process") (pid \(ppid))" : ""
    return ("\(name) from \(path) (pid \(pid)\(parent))", false)
}

func fail(_ message: String) -> Never {
    log(message)
    exit(1)
}

func prepare(assets: String) throws {
    let fm = FileManager.default
    let dir = home + "/.dockyard"
    try fm.createDirectory(atPath: dir + "/logs", withIntermediateDirectories: true)
    try fm.createDirectory(atPath: dir + "/run", withIntermediateDirectories: true)

    let saved: VMSettings?
    do { saved = try VMSettings.loadIfPresent(path: configPath) } catch { fail("cannot read \(configPath): \(error); correct it, or remove it to start from the defaults") }
    var settings = saved
        ?? VMSettings.defaults(home: home, assets: assets, cores: ProcessInfo.processInfo.processorCount,
                               physicalMemory: ProcessInfo.processInfo.physicalMemory)
    settings.kernel = assets + "/kernel"
    settings.initramfs = assets + "/initramfs"
    settings.shares[VMSettings.configShare] = dir + "/engine"
    if settings.macAddress == nil { settings.macAddress = VMSettings.randomMacAddress() }
    try fm.createDirectory(atPath: dir + "/engine", withIntermediateDirectories: true)
    try settings.save(path: configPath)

    try refreshRootImage(assets: assets, rootImage: settings.rootImage)

    if !fm.fileExists(atPath: settings.dataImage) {
        fm.createFile(atPath: settings.dataImage, contents: nil)
        let handle = try FileHandle(forWritingTo: URL(fileURLWithPath: settings.dataImage))
        try handle.truncate(atOffset: settings.dataImageGiB * VMSettings.gib)
        try handle.close()
        log("created \(settings.dataImageGiB) GiB sparse data disk")
    }
}

// The root image is cloned (APFS copy-on-write) whenever the bundled release changes; the data disk is never replaced.
func refreshRootImage(assets: String, rootImage: String) throws {
    let fm = FileManager.default
    let releaseFile = home + "/.dockyard/root-release"
    let bundledRelease = try String(contentsOfFile: assets + "/dockyard-release", encoding: .utf8)
    let installedRelease = try? String(contentsOfFile: releaseFile, encoding: .utf8)
    guard bundledRelease != installedRelease || !fm.fileExists(atPath: rootImage) else { return }
    try? fm.removeItem(atPath: rootImage)
    try fm.copyItem(atPath: assets + "/root.img", toPath: rootImage)
    try bundledRelease.write(toFile: releaseFile, atomically: true, encoding: .utf8)
    log("root image updated: \(bundledRelease.replacingOccurrences(of: "\n", with: " "))")
}

switch arguments.dropFirst().first {
case "prepare":
    guard let assets = option("--assets") else { fail("prepare needs --assets <dir>") }
    do { try prepare(assets: assets) } catch { fail("prepare failed: \(error)") }
case "run", nil:
    let settings: VMSettings
    do { settings = try VMSettings.load(path: configPath) } catch { fail("cannot read \(configPath): \(error); run prepare first") }
    // A helper still running, or still stopping, holds the disk images: this one could not boot, and must not swap its
    // root image underneath it.
    if let fd = try? Sockets.connectUnix(path: settings.controlSocket) {
        close(fd)
        fail("another dockyard-host is running this VM")
    }
    // launchd boots the VM at login and after a crash without a prepare, so an updated app would otherwise run its new
    // kernel on the previous root image, with its previous agent.
    do { try refreshRootImage(assets: (settings.kernel as NSString).deletingLastPathComponent, rootImage: settings.rootImage) }
    catch { fail("cannot update the root image: \(error)") }
    let helperPath = ((Bundle.main.executablePath ?? arguments[0]) as NSString).resolvingSymlinksInPath
    let gvproxy = UserNetwork.locate(helperDirectory: (helperPath as NSString).deletingLastPathComponent, home: home,
                                     exists: FileManager.default.isExecutableFile(atPath:))
    if gvproxy == nil {
        log("no gvproxy, so the VM uses Apple's NAT, and DNS proxies such as Cloudflare WARP cannot start while it runs; running dockyard setup adds it")
    }
    let helper = Helper(settings: settings, gvproxy: gvproxy,
                        idleSettingsPath: IdleSettings.path(home: home, environment: ProcessInfo.processInfo.environment))

    // Writing to a client that already hung up must fail with EPIPE, not kill the VM with every container in it.
    signal(SIGPIPE, SIG_IGN)
    // The handler only notes the sender, which a dispatch source cannot tell; the source does the stopping.
    var action = sigaction()
    action.__sigaction_u.__sa_sigaction = { _, info, _ in noteSender(info?.pointee.si_pid ?? 0) }
    action.sa_flags = SA_SIGINFO
    sigaction(SIGTERM, &action, nil)
    sigaction(SIGINT, &action, nil)
    var signalSources: [DispatchSourceSignal] = []
    for sig in [SIGTERM, SIGINT] {
        let source = DispatchSource.makeSignalSource(signal: sig, queue: .main)
        source.setEventHandler {
            let sender = describeSender(sig)
            // A stop no Dockyard app and not launchd asked for ends with a failure, so launchd starts the engine again,
            // and the next helper reports it.
            if !sender.fromLaunchd {
                try? "stopped by \(sender.text)".write(toFile: helper.lostMarker, atomically: true, encoding: .utf8)
            }
            helper.stop(by: sender.text, code: sender.fromLaunchd ? 0 : 75)
        }
        source.resume()
        signalSources.append(source)
    }
    helper.run()
    withExtendedLifetime((helper, signalSources)) { RunLoop.main.run() }
default:
    fail("usage: dockyard-host prepare --assets <dir> | run [--config <path>]")
}

#else
FileHandle.standardError.write(Data("dockyard-host runs on macOS only\n".utf8))
exit(1)
#endif
