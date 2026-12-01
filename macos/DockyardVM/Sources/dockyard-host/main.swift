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

func log(_ line: String) {
    FileHandle.standardError.write(Data("dockyard-host: \(line)\n".utf8))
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

    var settings = (try? VMSettings.load(path: configPath))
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

final class HostDialListener: NSObject, VZVirtioSocketListenerDelegate {
    func listener(_ listener: VZVirtioSocketListener, shouldAcceptNewConnection connection: VZVirtioSocketConnection,
                  from socketDevice: VZVirtioSocketDevice) -> Bool {
        let fd = dup(connection.fileDescriptor)
        connection.close()
        if fd >= 0 { HostDial.serve(fd) }
        return fd >= 0
    }
}

struct NetworkError: Error, CustomStringConvertible {
    let description: String
}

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

/// One boot of the VM, with the network it got for it.
final class Machine: NSObject, VZVirtualMachineDelegate {
    let settings: VMSettings
    let queue = DispatchQueue(label: "dockyard.vm")
    let vm: VZVirtualMachine
    let balloon: BalloonPolicy
    var currentMiB: UInt64
    var control: ControlClient!
    var stopping = false
    var finished = false
    /// Non-zero when the VM stops because something it needs failed, so launchd starts it again.
    var exitCode: Int32 = 0
    let hostDial = HostDialListener()
    let hostDialListener = VZVirtioSocketListener()
    let network: GuestNetwork?
    var onPorts: ([PublishedPort]) -> Void = { _ in }
    var onIdle: (Int64?) -> Void = { _ in }
    /// Once, on the main queue, when the VM is gone.
    var onStop: (Int32) -> Void = { exit($0) }

    init(settings: VMSettings, network: GuestNetwork?) throws {
        self.settings = settings
        self.network = network
        currentMiB = settings.memoryMiB
        balloon = BalloonPolicy(maximumMiB: settings.memoryMiB)

        let config = VZVirtualMachineConfiguration()
        config.platform = VZGenericPlatformConfiguration()
        config.cpuCount = max(VZVirtualMachineConfiguration.minimumAllowedCPUCount,
                              min(settings.cpus, VZVirtualMachineConfiguration.maximumAllowedCPUCount))
        config.memorySize = settings.memoryMiB * 1024 * 1024

        let boot = VZLinuxBootLoader(kernelURL: URL(fileURLWithPath: settings.kernel))
        boot.initialRamdiskURL = URL(fileURLWithPath: settings.initramfs)
        boot.commandLine = settings.commandLine
        config.bootLoader = boot

        config.storageDevices = [
            VZVirtioBlockDeviceConfiguration(attachment: try VZDiskImageStorageDeviceAttachment(
                url: URL(fileURLWithPath: settings.rootImage), readOnly: false)),
            VZVirtioBlockDeviceConfiguration(attachment: try VZDiskImageStorageDeviceAttachment(
                url: URL(fileURLWithPath: settings.dataImage), readOnly: false,
                cachingMode: .automatic, synchronizationMode: .fsync)),
        ]

        let device = VZVirtioNetworkDeviceConfiguration()
        device.attachment = network?.attachment ?? VZNATNetworkDeviceAttachment()
        if let mac = settings.macAddress.flatMap(VZMACAddress.init(string:)) { device.macAddress = mac }
        config.networkDevices = [device]

        var directories: [String: VZSharedDirectory] = [:]
        for (tag, path) in settings.shares where FileManager.default.fileExists(atPath: path) {
            directories[tag] = VZSharedDirectory(url: URL(fileURLWithPath: path), readOnly: tag == VMSettings.configShare)
        }
        let share = VZVirtioFileSystemDeviceConfiguration(tag: "dockyard")
        share.share = VZMultipleDirectoryShare(directories: directories)
        var sharing: [VZDirectorySharingDeviceConfiguration] = [share]
        if settings.rosetta, VZLinuxRosettaDirectoryShare.availability == .installed {
            let rosetta = VZVirtioFileSystemDeviceConfiguration(tag: "rosetta")
            rosetta.share = try VZLinuxRosettaDirectoryShare()
            sharing.append(rosetta)
        }
        config.directorySharingDevices = sharing

        config.socketDevices = [VZVirtioSocketDeviceConfiguration()]
        config.memoryBalloonDevices = [VZVirtioTraditionalMemoryBalloonDeviceConfiguration()]
        config.entropyDevices = [VZVirtioEntropyDeviceConfiguration()]

        FileManager.default.createFile(atPath: settings.consoleLog, contents: nil)
        let console = VZVirtioConsoleDeviceSerialPortConfiguration()
        console.attachment = VZFileHandleSerialPortAttachment(
            fileHandleForReading: nil,
            fileHandleForWriting: try FileHandle(forWritingTo: URL(fileURLWithPath: settings.consoleLog)))
        config.serialPorts = [console]

        try config.validate()
        vm = VZVirtualMachine(configuration: config, queue: queue)
        super.init()
        vm.delegate = self
    }

    /// Connects to the agent; the descriptor handed out is a dup the caller owns.
    lazy var connector: GuestConnector = { [unowned self] port, completion in
        self.queue.async {
            guard let device = self.vm.socketDevices.first as? VZVirtioSocketDevice else { completion(nil); return }
            device.connect(toPort: port) { result in
                switch result {
                case .success(let connection):
                    let fd = dup(connection.fileDescriptor)
                    connection.close()
                    completion(fd >= 0 ? fd : nil)
                case .failure:
                    completion(nil)
                }
            }
        }
    }

    func start(started: @escaping () -> Void) {
        queue.async {
            self.vm.start { result in
                if case .failure(let error) = result { fail("start failed: \(error.localizedDescription)") }
                log("VM started (\(self.settings.cpus) CPUs, \(self.settings.memoryMiB) MiB)")
                self.hostDialListener.delegate = self.hostDial
                (self.vm.socketDevices.first as? VZVirtioSocketDevice)?.setSocketListener(self.hostDialListener, forPort: VsockPort.hostDial)
                DispatchQueue.main.async {
                    self.control = ControlClient(connector: self.connector, log: log) { [weak self] message in self?.handle(message) }
                    self.control.start()
                    started()
                }
            }
        }
    }

    var state: String {
        switch vm.state {
        case .running: return "running"
        case .starting: return "starting"
        case .stopping: return "stopping"
        case .stopped: return "stopped"
        default: return "\(vm.state.rawValue)"
        }
    }

    func handle(_ message: ControlMessage) {
        switch message.type {
        case ControlType.ports:
            onPorts(message.ports ?? [])
            control.send(.clock(now: Date()))
        case ControlType.memory:
            onIdle(message.idleSeconds)
            guard let available = message.availableKb, let target = balloon.target(currentMiB: currentMiB, availableKb: available) else { return }
            currentMiB = target
            queue.async {
                (self.vm.memoryBalloonDevices.first as? VZVirtioTraditionalMemoryBalloonDevice)?.targetVirtualMachineMemorySize = target * 1024 * 1024
            }
        default:
            break
        }
    }

    func stop() {
        guard !stopping else { return }
        stopping = true
        log("stopping")
        control?.send(.stop)
        DispatchQueue.main.asyncAfter(deadline: .now() + 20) {
            guard !self.finished else { return }
            log("guest did not stop in time; forcing")
            self.queue.async { self.vm.stop { _ in DispatchQueue.main.async { self.finish(code: self.exitCode) } } }
        }
    }

    func finish(code: Int32) {
        guard !finished else { return }
        finished = true
        stopping = true
        network?.process.terminationHandler = nil
        network?.stop()
        control?.stop()
        onStop(code)
    }

    func guestDidStop(_ virtualMachine: VZVirtualMachine) {
        log("guest stopped")
        DispatchQueue.main.async { self.finish(code: self.exitCode) }
    }

    func virtualMachine(_ virtualMachine: VZVirtualMachine, didStopWithError error: Error) {
        log("VM stopped with error: \(error.localizedDescription)")
        DispatchQueue.main.async { self.finish(code: 1) }
    }
}

/// What lives as long as the process: the sockets on this Mac, and the VM behind them. After being idle for as long as
/// Dockyard's settings say the VM stops while the sockets stay, and the next docker command boots it again. All of it
/// on the main queue.
final class Helper {
    let settings: VMSettings
    let gvproxy: String?
    let idleSettingsPath: String
    var machine: Machine?
    /// The agent in the VM answers on the docker port.
    var ready = false
    /// Stopped for being idle: the process stays for the next docker command.
    var sleeping = false
    var waiting: [(String?) -> Void] = []
    var forwarder: PortForwarder!
    var dockerServer: DockerSocketServer?
    var agentServer: DockerSocketServer?
    var controlServer: ControlServer?
    lazy var gate = WakeGate(asleep: true) { [unowned self] done in DispatchQueue.main.async { self.wake(done) } }

    init(settings: VMSettings, gvproxy: String?, idleSettingsPath: String) {
        self.settings = settings
        self.gvproxy = gvproxy
        self.idleSettingsPath = idleSettingsPath
    }

    var agentSocket: String { (settings.controlSocket as NSString).deletingLastPathComponent + "/" + AgentContract.agentSocketName }

    /// Through whichever VM runs now; nothing while none answers.
    lazy var connector: GuestConnector = { [unowned self] port, completion in
        DispatchQueue.main.async {
            guard self.ready, let machine = self.machine else { completion(nil); return }
            machine.connector(port, completion)
        }
    }

    func run() {
        forwarder = PortForwarder(connector: connector, log: log)
        do {
            dockerServer = try DockerSocketServer(path: settings.dockerSocket, gate: gate, connector: connector)
            agentServer = try DockerSocketServer(path: agentSocket, guestPort: VsockPort.api, connector: connector)
            controlServer = try ControlServer(path: settings.controlSocket,
                                              status: { [unowned self] in DispatchQueue.main.sync { self.status() } },
                                              stop: { [unowned self] in DispatchQueue.main.async { self.stop() } },
                                              start: { [unowned self] in DispatchQueue.main.async { self.wake { _ in } } })
        } catch {
            fail("cannot listen: \(error)")
        }
        NSWorkspace.shared.notificationCenter.addObserver(forName: NSWorkspace.didWakeNotification, object: nil, queue: .main) { [weak self] _ in
            self?.machine?.control?.send(.clock(now: Date()))
        }
        do { try forwarder.serveDns(hostPort: AgentContract.domainDnsPort) } catch { log("container domains do not resolve on this Mac: \(error)") }
        forwarder.serveDomainRelay()
        log("docker socket at \(settings.dockerSocket)")
        boot()
    }

    func boot() {
        var network: GuestNetwork?
        if let gvproxy {
            do { network = try GuestNetwork(gvproxy: gvproxy, settings: settings) } catch { fail("cannot start the VM's network: \(error)") }
        }
        let machine: Machine
        do { machine = try Machine(settings: settings, network: network) } catch { network?.stop(); fail("invalid VM configuration: \(error)") }
        network?.process.terminationHandler = { [weak machine] _ in
            DispatchQueue.main.async {
                guard let machine, !machine.stopping else { return }
                log("gvproxy exited, so the VM has no network; stopping, for launchd to start it again")
                machine.exitCode = 1
                machine.stop()
            }
        }
        machine.onPorts = { [weak self] ports in self?.forwarder.apply(ports) }
        machine.onIdle = { [weak self] idle in DispatchQueue.main.async { self?.idle(idle) } }
        machine.onStop = { [unowned self] code in self.stopped(code) }
        self.machine = machine
        machine.start { [unowned self] in self.waitForEngine(machine, until: Date().addingTimeInterval(90)) }
    }

    /// The agent takes docker connections once it listens; one before that would only be closed.
    func waitForEngine(_ machine: Machine, until: Date) {
        machine.connector(VsockPort.docker) { fd in
            DispatchQueue.main.async {
                if let fd { close(fd) }
                guard self.machine === machine, !machine.stopping else { return }
                if fd != nil {
                    self.ready = true
                    self.gate.asleep = false
                    self.release(nil)
                } else if Date() < until {
                    DispatchQueue.main.asyncAfter(deadline: .now() + 0.5) { self.waitForEngine(machine, until: until) }
                } else {
                    self.release("The Linux engine did not answer within 90 seconds")
                }
            }
        }
    }

    func release(_ problem: String?) {
        let done = waiting
        waiting = []
        done.forEach { $0(problem) }
    }

    func wake(_ done: @escaping (String?) -> Void) {
        if ready, machine != nil { done(nil); return }
        waiting.append(done)
        // Booting already, or stopping, after which stopped() boots it again for these.
        guard machine == nil else { return }
        log("a docker command starts the engine again")
        sleeping = false
        boot()
    }

    func idle(_ seconds: Int64?) {
        guard let machine, ready, !machine.stopping else { return }
        let wanted = IdleSettings.read(path: idleSettingsPath)
        machine.control.send(.saver(wanted))
        guard wanted.stopDue(idleSeconds: seconds), let seconds else { return }
        log("idle for \(seconds / 60) minutes: stopping the engine until the next docker command")
        sleeping = true
        ready = false
        gate.asleep = true
        machine.stop()
    }

    func status() -> String {
        let state = machine.map { ready ? $0.state : ($0.stopping ? "stopping" : "starting") } ?? "stopped"
        return "{\"state\":\"\(state)\",\"idle\":\(sleeping),\"memoryMiB\":\(machine?.currentMiB ?? 0),\"ports\":\(forwarder?.open.count ?? 0)}"
    }

    func stop() {
        sleeping = false
        if let machine { machine.stop() } else { finish(code: 0) }
    }

    func stopped(_ code: Int32) {
        machine = nil
        ready = false
        gate.asleep = true
        forwarder.apply([])
        guard sleeping, code == 0 else { finish(code: code); return }
        log("the engine stopped after being idle; the next docker command starts it again")
        if !waiting.isEmpty {
            sleeping = false
            boot()
        }
    }

    func finish(code: Int32) {
        release("The Linux engine stopped")
        forwarder?.stopAll()
        dockerServer?.stop()
        agentServer?.stop()
        unlink(agentSocket)
        controlServer?.stop()
        unlink(settings.dockerSocket)
        unlink(settings.controlSocket)
        exit(code)
    }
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
    signal(SIGTERM, SIG_IGN)
    signal(SIGINT, SIG_IGN)
    var signalSources: [DispatchSourceSignal] = []
    for sig in [SIGTERM, SIGINT] {
        let source = DispatchSource.makeSignalSource(signal: sig, queue: .main)
        source.setEventHandler { helper.stop() }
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
