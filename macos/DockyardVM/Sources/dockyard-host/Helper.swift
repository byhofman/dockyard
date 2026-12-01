import DockyardVMCore
import Foundation

#if os(macOS)
import AppKit
import Virtualization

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

#endif
