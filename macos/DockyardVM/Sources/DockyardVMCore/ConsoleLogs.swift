import Foundation
#if canImport(Darwin)
import Darwin
#else
import Glibc
#endif

/// The VM's console logs of earlier runs, so the oops that started a crash can still be read after the restart:
/// vm-console.log is this run's, vm-console.1.log the run before, and so on up to `keep` runs, each cut to its last
/// `maxBytes`, where a panic ends.
public enum ConsoleLogs {
    public static let keep = 5
    public static let maxBytes = 4 * 1024 * 1024

    public static func numbered(_ path: String, _ n: Int) -> String {
        guard n > 0 else { return path }
        let ext = (path as NSString).pathExtension
        let base = (path as NSString).deletingPathExtension
        return ext.isEmpty ? "\(base).\(n)" : "\(base).\(n).\(ext)"
    }

    public static func all(_ path: String, keep: Int = keep) -> [String] {
        (0..<keep).map { numbered(path, $0) }
    }

    /// Before a run: the oldest goes, each moves up one, and the current log becomes .1.
    public static func rotate(_ path: String, keep: Int = keep, maxBytes: Int = maxBytes) {
        let fm = FileManager.default
        try? fm.removeItem(atPath: numbered(path, keep - 1))
        for n in stride(from: keep - 2, through: 0, by: -1) where fm.fileExists(atPath: numbered(path, n)) {
            try? fm.moveItem(atPath: numbered(path, n), toPath: numbered(path, n + 1))
        }
        cut(numbered(path, 1), to: maxBytes)
    }

    static func cut(_ path: String, to maxBytes: Int) {
        guard let handle = FileHandle(forReadingAtPath: path) else { return }
        defer { try? handle.close() }
        guard let size = try? handle.seekToEnd(), size > UInt64(maxBytes) else { return }
        try? handle.seek(toOffset: size - UInt64(maxBytes))
        guard let tail = try? handle.readToEnd() else { return }
        // The dashboard names a run by when its log was last written.
        let ended = try? FileManager.default.attributesOfItem(atPath: path)[.modificationDate]
        try? tail.write(to: URL(fileURLWithPath: path), options: .atomic)
        if let ended { try? FileManager.default.setAttributes([.modificationDate: ended], ofItemAtPath: path) }
    }

    /// The panic line in what the console wrote since the last look, and where to look from next time. Virtualization.framework
    /// leaves a guest that resets after a panic hanging, so the helper reads the panic here instead of waiting for silence.
    public static func panic(in path: String, from offset: UInt64) -> (line: String?, next: UInt64) {
        guard let handle = FileHandle(forReadingAtPath: path) else { return (nil, offset) }
        defer { try? handle.close() }
        guard let size = try? handle.seekToEnd(), size > offset else { return (nil, min(offset, (try? handle.offsetInFile) ?? offset)) }
        try? handle.seek(toOffset: offset)
        let text = String(decoding: (try? handle.readToEnd()) ?? Data(), as: UTF8.self)
        let line = text.components(separatedBy: .newlines).first { $0.contains("Kernel panic - not syncing") }
        return (line.map { String($0.drop { $0 != "K" }).trimmingCharacters(in: .whitespaces) }, size)
    }
}
