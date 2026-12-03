namespace Dockyard.Engine;

// vsock ports between the Mac's dockyard-host and the agent in its VM. Docker is also the TCP port the agent serves the
// engine to Windows on.
public static class VsockPorts
{
    public const int Docker = 2375;
    public const int Forward = 2376;
    public const int Control = 2377;
    // The other way: the agent dials the host, for host.docker.internal.
    public const int HostDial = 2378;
    public const int Api = 2379;
}
