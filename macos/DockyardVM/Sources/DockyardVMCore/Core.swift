import Foundation

public enum VsockPort {
    public static let docker: UInt32 = 2375
    public static let forward: UInt32 = 2376
    public static let control: UInt32 = 2377
    public static let hostDial: UInt32 = 2378
    public static let api: UInt32 = 2379
}

/// Everything the helper needs to boot the VM; stored as ~/.dockyard/vm.json.
public struct VMSettings: Codable, Equatable {
    public var cpus: Int
    public var memoryMiB: UInt64
    public var kernel: String
    public var initramfs: String
    public var rootImage: String
    public var dataImage: String
    public var dataImageGiB: UInt64
    public var consoleLog: String
    public var dockerSocket: String
    public var controlSocket: String
    public var shares: [String: String]
    public var rosetta: Bool
    public var commandLine: String
    /// Kept so that the guest keeps its address: gvproxy gives this MAC address a static lease.
    public var macAddress: String?

    public static let gib: UInt64 = 1024 * 1024 * 1024
    /// ~/.dockyard/engine, read by the guest at boot: the only folder that is shared read-only.
    public static let configShare = "config"

    /// Defaults: all cores, half the RAM capped at 8 GiB, the macOS folders bind mounts usually need.
    public static func defaults(home: String, assets: String, cores: Int, physicalMemory: UInt64) -> VMSettings {
        let dir = home + "/.dockyard"
        return VMSettings(
            cpus: max(1, cores),
            memoryMiB: min(physicalMemory / 2, 8 * gib) / (1024 * 1024),
            kernel: assets + "/kernel",
            initramfs: assets + "/initramfs",
            rootImage: dir + "/root.img",
            dataImage: dir + "/data.img",
            dataImageGiB: 64,
            consoleLog: dir + "/logs/vm-console.log",
            dockerSocket: dir + "/docker.sock",
            controlSocket: dir + "/run/vm.sock",
            shares: [
                "Users": "/Users",
                "Volumes": "/Volumes",
                "private_tmp": "/private/tmp",
                "private_var_folders": "/private/var/folders",
            ],
            rosetta: true,
            commandLine: "console=hvc0 root=/dev/vda rootfstype=ext4 modules=ext4,virtio_blk rw quiet",
            macAddress: randomMacAddress())
    }

    /// Locally administered and unicast, as a generated MAC address has to be.
    public static func randomMacAddress() -> String {
        var bytes = (0..<6).map { _ in UInt8.random(in: 0...255) }
        bytes[0] = (bytes[0] & 0xFE) | 0x02
        return bytes.map { String(format: "%02x", $0) }.joined(separator: ":")
    }

    public static func load(path: String) throws -> VMSettings {
        try JSONDecoder().decode(VMSettings.self, from: Data(contentsOf: URL(fileURLWithPath: path)))
    }

    public func save(path: String) throws {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
        try encoder.encode(self).write(to: URL(fileURLWithPath: path), options: .atomic)
    }
}

/// Decides how much memory the guest keeps, so memory it does not use goes back to macOS.
public struct BalloonPolicy {
    public let minimumMiB: UInt64
    public let maximumMiB: UInt64
    public let headroomMiB: UInt64
    public let lowWaterMiB: UInt64
    public let stepMiB: UInt64

    public init(maximumMiB: UInt64, minimumMiB: UInt64 = 1024, headroomMiB: UInt64 = 768, lowWaterMiB: UInt64 = 512, stepMiB: UInt64 = 256) {
        self.maximumMiB = maximumMiB
        self.minimumMiB = min(minimumMiB, maximumMiB)
        self.headroomMiB = headroomMiB
        self.lowWaterMiB = lowWaterMiB
        self.stepMiB = stepMiB
    }

    /// The guest reports MemAvailable inside its current allowance; returns a new allowance, or nil to keep it.
    public func target(currentMiB: UInt64, availableKb: UInt64) -> UInt64? {
        let availableMiB = availableKb / 1024
        let desired: UInt64
        if availableMiB < lowWaterMiB {
            desired = currentMiB + max(1024, lowWaterMiB - availableMiB + headroomMiB)
        } else {
            let used = currentMiB > availableMiB ? currentMiB - availableMiB : 0
            desired = used + headroomMiB
        }
        let clamped = min(max(desired, minimumMiB), maximumMiB)
        let delta = clamped > currentMiB ? clamped - currentMiB : currentMiB - clamped
        return delta >= stepMiB || (clamped > currentMiB && availableMiB < lowWaterMiB) ? clamped : nil
    }
}

public struct PublishedPort: Codable, Hashable {
    public var `protocol`: String
    public var hostIp: String
    public var port: Int

    public init(protocol: String, hostIp: String, port: Int) {
        self.protocol = `protocol`
        self.hostIp = hostIp
        self.port = port
    }

    public var forwardHeader: String { "\(`protocol`) \(port)\n" }
}

public enum PortTable {
    /// Listeners to open and close so the Mac exposes exactly the ports the guest publishes.
    public static func reconcile(open current: Set<PublishedPort>, desired: [PublishedPort]) -> (open: [PublishedPort], close: [PublishedPort]) {
        let wanted = Set(desired)
        let toOpen = wanted.subtracting(current).sorted { ($0.port, $0.protocol) < ($1.port, $1.protocol) }
        let toClose = current.subtracting(wanted).sorted { ($0.port, $0.protocol) < ($1.port, $1.protocol) }
        return (toOpen, toClose)
    }
}

/// Newline-delimited JSON shared with dockyard-agent.
public struct ControlMessage: Codable, Equatable {
    public var type: String
    public var ports: [PublishedPort]?
    public var totalKb: UInt64?
    public var availableKb: UInt64?
    public var unixNs: Int64?

    public init(type: String, ports: [PublishedPort]? = nil, totalKb: UInt64? = nil, availableKb: UInt64? = nil, unixNs: Int64? = nil) {
        self.type = type
        self.ports = ports
        self.totalKb = totalKb
        self.availableKb = availableKb
        self.unixNs = unixNs
    }

    public static func clock(now: Date) -> ControlMessage {
        ControlMessage(type: "clock", unixNs: Int64(now.timeIntervalSince1970 * 1_000_000_000))
    }

    public static let stop = ControlMessage(type: "stop")

    public func line() -> Data {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.sortedKeys]
        var data = (try? encoder.encode(self)) ?? Data()
        data.append(0x0A)
        return data
    }
}

/// Splits a byte stream into lines.
public struct LineBuffer {
    var pending = Data()

    public init() {}

    public mutating func append(_ data: Data) -> [String] {
        pending.append(data)
        var lines: [String] = []
        while let index = pending.firstIndex(of: 0x0A) {
            let line = pending[pending.startIndex..<index]
            lines.append(String(decoding: line, as: UTF8.self))
            pending.removeSubrange(pending.startIndex...index)
        }
        return lines
    }
}

/// UDP datagrams over a stream: [length:2 big-endian][payload], as dockyard-agent expects.
public enum UdpFrame {
    public static func encode(_ payload: Data) -> Data {
        precondition(payload.count <= Int(UInt16.max))
        var frame = Data([UInt8(payload.count >> 8), UInt8(payload.count & 0xFF)])
        frame.append(payload)
        return frame
    }

    public static func decode(_ buffer: inout Data) -> Data? {
        guard buffer.count >= 2 else { return nil }
        let start = buffer.startIndex
        let length = Int(buffer[start]) << 8 | Int(buffer[start + 1])
        guard buffer.count >= 2 + length else { return nil }
        let payload = buffer.subdata(in: (start + 2)..<(start + 2 + length))
        buffer.removeSubrange(start..<(start + 2 + length))
        return payload
    }
}

/// The guest's network: gvproxy, a user-space stack that opens the guest's connections as this user's own sockets and
/// answers its DNS through macOS's resolver. Apple's NAT attachment would make macOS run its DNS proxy on port 53 for as
/// long as the VM runs, and Cloudflare WARP and other DNS proxies cannot start next to that.
public enum UserNetwork {
    public static let subnet = "192.168.127.0/24"
    public static let gateway = "192.168.127.1"
    public static let guest = "192.168.127.2"
    /// gvproxy maps this address to the Mac's 127.0.0.1; the agent blocks it, so host.docker.internal and its refused
    /// ports stay the only way from a container to this Mac.
    public static let macLoopback = "192.168.127.254"
    /// The first datagram from a vfkit-style client, by which gvproxy learns where to send the guest's frames.
    public static let handshake = Data("VFKT".utf8)

    /// No forwards and no DNS zones of gvproxy's own: published ports go over vsock, and names are the agent's.
    public static func config(socket: String, macAddress: String?, logFile: String) -> String {
        var lines = [
            "log-level: info",
            "log-file: \(logFile)",
            "interfaces:",
            "  vfkit: unixgram://\(socket)",
            "stack:",
            "  mtu: 1500",
            "  subnet: \(subnet)",
            "  gatewayIP: \(gateway)",
            "  deviceIP: \(guest)",
            "  hostIP: \(macLoopback)",
        ]
        if let macAddress {
            lines += ["  dhcpStaticLeases:", "    \(guest): \(macAddress)"]
        }
        return lines.joined(separator: "\n") + "\n"
    }

    /// Dockyard's own copy next to the helper wins over the one setup put in ~/.dockyard/bin.
    public static func locate(helperDirectory: String, home: String, exists: (String) -> Bool) -> String? {
        [helperDirectory + "/gvproxy", home + "/.dockyard/bin/gvproxy"].first(where: exists)
    }
}

/// Container domains on this Mac: they resolve to 127.77.0.1, a loopback alias Dockyard's LaunchDaemon adds at boot,
/// where ports 80 and 443 lead to the proxy's relay entry points in the guest. An address nothing else uses cannot clash
/// with a server, or a published port, on 127.0.0.1:80.
public enum DomainRelay {
    public static let address = "127.77.0.1"
    public static let ports: [(host: Int, guest: Int)] = [(80, 2382), (443, 2383)]
}
