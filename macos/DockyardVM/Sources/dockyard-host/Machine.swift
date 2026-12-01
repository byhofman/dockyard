import DockyardVMCore
import Foundation

#if os(macOS)
import AppKit
import Virtualization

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

#endif
