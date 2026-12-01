import DockyardVMCore
import Foundation

#if os(macOS)
import AppKit
import Virtualization

struct NetworkError: Error, CustomStringConvertible {
    let description: String
}

#endif
