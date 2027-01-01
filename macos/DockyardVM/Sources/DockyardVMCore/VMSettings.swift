import Foundation
#if canImport(Darwin)
import Darwin
#else
import Glibc
#endif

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
            dockerSocket: dir + "/" + AgentContract.engineSocketName,
            controlSocket: dir + "/" + AgentContract.runDirectory + "/vm.sock",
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

    /// A kernel that oopsed or locked up never recovers by itself. Panicking on it from the first instruction, and resetting
    /// ten seconds later, covers a crash before the guest's init can ask for the same.
    static let crashArguments = ["oops=panic", "softlockup_panic=1", "panic=10"]

    /// `commandLine` with what it does not say itself yet: an install's vm.json keeps the one it was made with.
    public var bootCommandLine: String {
        let given = commandLine.split(separator: " ").map(String.init)
        let names = Set(given.map { $0.prefix { $0 != "=" } })
        return (given + Self.crashArguments.filter { !names.contains($0.prefix { $0 != "=" }) }).joined(separator: " ")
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

    /// Nil only when there is no file yet: one that cannot be read throws, rather than being replaced by the defaults.
    public static func loadIfPresent(path: String) throws -> VMSettings? {
        FileManager.default.fileExists(atPath: path) ? try load(path: path) : nil
    }

    public func save(path: String) throws {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
        try encoder.encode(self).write(to: URL(fileURLWithPath: path), options: .atomic)
    }
}
