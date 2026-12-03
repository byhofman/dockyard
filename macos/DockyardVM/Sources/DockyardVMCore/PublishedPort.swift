import Foundation
#if canImport(Darwin)
import Darwin
#else
import Glibc
#endif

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
