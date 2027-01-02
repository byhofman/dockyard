import DockyardVMCore
import Foundation

#if os(macOS)
import AppKit
import Virtualization

/// What lives as long as the process: the sockets on this Mac, and the VM behind them. After being idle for as long as
/// Dockyard's settings say the VM stops while the sockets stay, and the next docker command boots it again. All of it
/// on the main queue.
final class Helper {
    /// How long a VM stopped to be restarted waits for the app that stopped it to start it again.
    static let restartGrace: TimeInterval = 120

    let settings: VMSettings
    let gvproxy: String?
    let idleSettingsPath: String
    var machine: Machine?
    /// The agent in the VM answers on the docker port.
    var ready = false
    /// Stopped for being idle: the process stays for the next docker command.
    var sleeping = false
    /// Stopped for an update or new settings: the process stays, and starts the VM again if nobody else does.
    var awaitingRestart = false
    var waiting: [(String?) -> Void] = []
    var forwarder: PortForwarder!
    var dockerServer: DockerSocketServer?
    var agentServer: DockerSocketServer?
    var controlServer: ControlServer?
    var health = EngineHealth()
    var recovery = EngineRecovery()
    var healthTimer: DispatchSourceTimer?
    /// Written by a helper that was stopped without being asked, read by the one launchd starts next.
    var lostMarker: String { (settings.controlSocket as NSString).deletingLastPathComponent + "/lost-stop" }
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
                                              stop: { [unowned self] requester in DispatchQueue.main.async { self.stop(by: requester) } },
                                              start: { [unowned self] in DispatchQueue.main.async { self.startAsked() } },
                                              stopToRestart: { [unowned self] requester in DispatchQueue.main.async { self.stopToRestart(by: requester) } },
                                              recovery: { [unowned self] in DispatchQueue.main.sync { self.recovery.wire } })
        } catch {
            fail("cannot listen: \(error)")
        }
        NSWorkspace.shared.notificationCenter.addObserver(forName: NSWorkspace.didWakeNotification, object: nil, queue: .main) { [weak self] _ in
            self?.machine?.control?.send(.clock(now: Date()))
            // A Mac that slept heard nothing from the guest meanwhile, which says nothing about its health.
            self?.health.reset()
            self?.machine?.lastHeard = Date()
            self?.machine?.bootedAt = Date()
        }
        if let text = try? String(contentsOfFile: lostMarker, encoding: .utf8) {
            let modified = (try? FileManager.default.attributesOfItem(atPath: lostMarker)[.modificationDate] as? Date) ?? Date()
            unlink(lostMarker)
            recovery.restartedByLaunchd(text.trimmingCharacters(in: .whitespacesAndNewlines), at: modified)
        }
        startHealthChecks()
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
        do { machine = try Machine(settings: bootSettings(), network: network) } catch { network?.stop(); fail("invalid VM configuration: \(error)") }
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
        machine.onStop = { [unowned self] code, lost in self.stopped(code, lost: lost) }
        self.machine = machine
        machine.start { [unowned self] in self.waitForEngine(machine) }
    }

    /// The agent takes docker connections once it listens; one before that would only be closed. How long that may take is
    /// for the health check to say: a guest that crashed while booting can leave a connection without any answer.
    func waitForEngine(_ machine: Machine) {
        machine.connector(VsockPort.docker) { fd in
            DispatchQueue.main.async {
                if let fd { close(fd) }
                guard self.machine === machine, !machine.stopping else { return }
                if fd != nil {
                    self.ready = true
                    self.gate.asleep = false
                    self.health.reset()
                    machine.lastHeard = Date()
                    self.recovery.answers()
                    if self.recovery.isStarting {
                        self.recovery.started()
                        log(self.recovery.text)
                    }
                    self.release(nil)
                } else {
                    DispatchQueue.main.asyncAfter(deadline: .now() + 0.5) { self.waitForEngine(machine) }
                }
            }
        }
    }

    func release(_ problem: String?) {
        let done = waiting
        waiting = []
        done.forEach { $0(problem) }
    }

    func startAsked() {
        if recovery.state == .gaveUp { recovery.clear() }
        awaitingRestart = false
        wake { _ in }
    }

    /// What prepare wrote since this process started: an update can bring a new kernel and root image while it waits to
    /// restart. The sockets stay where they were.
    func bootSettings() -> VMSettings {
        guard var fresh = try? VMSettings.load(path: configPath) else { return settings }
        fresh.dockerSocket = settings.dockerSocket
        fresh.controlSocket = settings.controlSocket
        do { try refreshRootImage(assets: (fresh.kernel as NSString).deletingLastPathComponent, rootImage: fresh.rootImage) }
        catch { log("cannot update the root image, so the VM boots the one it has: \(error)") }
        return fresh
    }

    func stopToRestart(by requester: String) {
        log("stop, to be started again, asked by \(requester)")
        recovery.clear()
        guard let machine else { return }
        sleeping = true
        awaitingRestart = true
        ready = false
        gate.asleep = true
        machine.stop()
        DispatchQueue.main.asyncAfter(deadline: .now() + Self.restartGrace) { [weak self] in
            guard let self, self.awaitingRestart, self.machine == nil else { return }
            self.awaitingRestart = false
            self.sleeping = false
            self.recover("\(requester) stopped it to start it again and did not within \(Int(Self.restartGrace)) seconds")
        }
    }

    func wake(_ done: @escaping (String?) -> Void) {
        if ready, machine != nil { done(nil); return }
        waiting.append(done)
        // Booting already, or stopping, after which stopped() boots it again for these. While an update replaces its
        // files, a docker command waits for the start that follows.
        guard machine == nil, !awaitingRestart else { return }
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
        return "{\"state\":\"\(state)\",\"idle\":\(sleeping),\"memoryMiB\":\(machine?.currentMiB ?? 0),\"ports\":\(forwarder?.open.count ?? 0),\"healthy\":\(!health.unhealthy)}"
    }

    func stop(by requester: String, code: Int32 = 0) {
        log("stop asked by \(requester)")
        sleeping = false
        awaitingRestart = false
        recovery.clear()
        if let machine {
            if code != 0 { machine.exitCode = code }
            machine.stop()
        } else { finish(code: code) }
    }

    func stopped(_ code: Int32, lost: String?) {
        machine = nil
        ready = false
        gate.asleep = true
        forwarder.apply([])
        if let lost {
            recover(lost)
            return
        }
        guard sleeping, code == 0 else { finish(code: code); return }
        log(awaitingRestart ? "the engine stopped, to be started again" : "the engine stopped after being idle; the next docker command starts it again")
        if !waiting.isEmpty, !awaitingRestart {
            sleeping = false
            boot()
        }
    }

    // Sockets stay, and a docker command meanwhile boots the engine at once, as after an idle stop.
    func recover(_ reason: String) {
        guard let wait = recovery.lost(reason, at: Date()) else {
            log(recovery.text)
            release(recovery.text)
            return
        }
        log(recovery.text)
        DispatchQueue.main.asyncAfter(deadline: .now() + wait) { [weak self] in
            guard let self, self.machine == nil, self.recovery.isStarting else { return }
            self.boot()
        }
    }

    func startHealthChecks() {
        let timer = DispatchSource.makeTimerSource(queue: .main)
        timer.schedule(deadline: .now() + EngineHealth.every, repeating: EngineHealth.every)
        timer.setEventHandler { [weak self] in self?.checkHealth() }
        timer.resume()
        healthTimer = timer
    }

    func checkHealth() {
        guard let machine, !machine.stopping else { return }
        let console = ConsoleLogs.panic(in: machine.settings.consoleLog, from: machine.consoleRead)
        machine.consoleRead = console.next
        if let panic = console.line {
            ready = false
            gate.asleep = true
            machine.kill("the Linux kernel panicked (\(panic))")
            return
        }
        guard ready else {
            judgeBoot(machine)
            return
        }
        let silence = EngineHealth.silence(lastHeard: machine.lastHeard, now: Date())
        machine.connector(VsockPort.docker) { fd in
            DispatchQueue.global().async {
                let problem = fd.map { DockerPing.problem($0, timeout: EngineHealth.pingTimeout) } ?? "the agent in the VM does not take docker connections"
                if let fd { close(fd) }
                DispatchQueue.main.async { self.judge(machine, problem: problem ?? silence) }
            }
        }
    }

    func judgeBoot(_ machine: Machine) {
        let now = Date()
        machine.bootedAt = BootHealth.countedFrom(bootedAt: machine.bootedAt, lastCheck: machine.bootCheckedAt, now: now)
        machine.bootCheckedAt = now
        switch BootHealth.check(bootedAt: machine.bootedAt, now: now) {
        case .booting: break
        case .late(let problem):
            log("the Linux engine \(problem)")
            release("The Linux engine \(problem)")
            recovery.unhealthy(problem, since: machine.bootedAt)
        case .restart(let reason): machine.kill(reason)
        }
    }

    func judge(_ checked: Machine, problem: String?) {
        guard machine === checked, ready, !checked.stopping else { return }
        switch health.check(problem: problem, now: Date()) {
        case .healthy: break
        case .recovered:
            log("the Linux engine answers again")
            recovery.answers()
        case .failing(let problem): log("health check failed: \(problem)")
        case .unhealthy(let problem):
            log("the Linux engine is unhealthy: \(problem)")
            recovery.unhealthy(problem, since: health.failingSince ?? Date())
        case .restart(let reason):
            ready = false
            gate.asleep = true
            checked.kill(reason)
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
