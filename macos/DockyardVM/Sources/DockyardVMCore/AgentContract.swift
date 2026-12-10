// Generated from the C# definitions by SwiftContractTests in tests/Dockyard.Agent.Tests; do not edit. Change the C#,
// then run those tests with DOCKYARD_WRITE_SWIFT_CONTRACT=1.
import Foundation

/// vsock ports between dockyard-host and the agent in the VM.
public enum VsockPort {
    public static let docker: UInt32 = 2375
    public static let forward: UInt32 = 2376
    public static let control: UInt32 = 2377
    public static let hostDial: UInt32 = 2378
    public static let api: UInt32 = 2379
}

/// What a ControlMessage is.
public enum ControlType {
    public static let ports = "ports"
    public static let memory = "memory"
    public static let clock = "clock"
    public static let saver = "saver"
    public static let stop = "stop"
}

/// The lines on run/vm.sock: a command from setup and the helper's reply.
public enum VmControl {
    public static let status = "status"
    public static let start = "start"
    public static let stop = "stop"
    public static let starting = "starting"
    public static let stopping = "stopping"
    public static let unknown = "unknown command"
    public static let stopToRestart = "stop-to-restart"
    public static let recovery = "recovery"
    public static let noRecovery = "none"
    public static let recoveryUnhealthy = "unhealthy"
    public static let recoveryStarting = "starting"
    public static let recoveryRestarted = "restarted"
    public static let recoveryGaveUp = "gave-up"
}

/// The JSON keys the agent reads and writes.
public enum ControlKeys {
    public static let message: Set<String> = ["availableKb", "freeAfterSeconds", "idleSeconds", "ports", "totalKb", "type", "unixNs"]
    public static let publishedPort: Set<String> = ["hostIp", "port", "protocol"]
}

public enum AgentContract {
    public static let userAgent = "Dockyard"
    public static let macLoopbackNat = "192.168.127.254"
    public static let domainRelayAddress = "127.77.0.1"
    public static let domainRelayPorts: [(host: Int, guest: Int)] = [(80, 2382), (443, 2383)]
    public static let domainDnsPort = 15353
    public static let portRange: ClosedRange<Int> = 1...65535
    public static let refusedOnMac: Set<Int> = [2353, 2354, 2375, 2376, 2377, 2378, 2379, 2380, 2381, 2382, 2383, 2384, 15353]
    public static let runDirectory = "run"
    public static let agentSocketName = "agent.sock"
    public static let engineSocketName = "docker.sock"
    public static let freeMemoryAfterMinutesKey = "FreeMemoryAfterMinutes"
    public static let stopEngineAfterMinutesKey = "StopEngineAfterMinutes"
    public static let defaultFreeMinutes: Int64 = 5
    public static let defaultStopMinutes: Int64 = 0
    public static let forwardHeaderOfTcp80 = "tcp 80\n"
    public static let udpFrameOfAbc: [UInt8] = [0, 3, 97, 98, 99]
}
