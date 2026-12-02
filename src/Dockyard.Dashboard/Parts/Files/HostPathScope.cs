using Dockyard.Dashboard.Common;
using Dockyard.Engine.Transport;
using Dockyard.Hosts;

namespace Dockyard.Dashboard.Parts.Files;

// Which values in a container's details can name paths on this computer. Compose's project labels name where compose
// ran: on Windows any engine's containers carry this computer's drive paths there, elsewhere only a local engine's do.
// A Linux container cannot use a Windows drive path itself, so one in its labels or environment came from the host,
// which is this computer when the engine runs here.
readonly record struct HostPathScope(HostOs Host, bool ComposeLabels, bool DrivePaths)
{
    public static HostPathScope For(HostOs host, EngineId? engine, EndpointKind endpoint, bool windowsEngine)
    {
        var local = HostFolder.EngineIsLocal(host, engine, endpoint, windowsEngine);
        return host == HostOs.Windows ? new(host, ComposeLabels: true, DrivePaths: local && !windowsEngine) : new(host, ComposeLabels: local, DrivePaths: false);
    }
}
