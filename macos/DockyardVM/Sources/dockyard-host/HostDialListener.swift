import DockyardVMCore
import Foundation

#if os(macOS)
import AppKit
import Virtualization

final class HostDialListener: NSObject, VZVirtioSocketListenerDelegate {
    func listener(_ listener: VZVirtioSocketListener, shouldAcceptNewConnection connection: VZVirtioSocketConnection,
                  from socketDevice: VZVirtioSocketDevice) -> Bool {
        let fd = dup(connection.fileDescriptor)
        connection.close()
        if fd >= 0 { HostDial.serve(fd) }
        return fd >= 0
    }
}

#endif
