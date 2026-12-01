using System.ComponentModel;
using System.Net.Sockets;

namespace Dockyard.Engine;

// The failures Dockyard expects and whose message is fit to read: the engine's and the agent's answers, the transport, the
// file system, a process that could not start, and the InvalidOperationException and ArgumentException Dockyard's own
// code throws with a sentence. Anything else is a bug, and its message alone says nothing useful.
public static class KnownFailures
{
    public static bool IsKnown(Exception e) => e is EngineUnavailableException or DockerException or DockerContextException
        or IOException or SocketException or HttpRequestException or TimeoutException or UnauthorizedAccessException
        or Win32Exception or InvalidOperationException or ArgumentException
        && e is not (ObjectDisposedException or ArgumentNullException or ArgumentOutOfRangeException);
}
