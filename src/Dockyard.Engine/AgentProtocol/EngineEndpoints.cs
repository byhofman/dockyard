namespace Dockyard.Engine;

// Where Dockyard's Linux engine and the agent next to it are reached: bound by the agent and dockyard-host, dialled by the
// apps.
public static class EngineEndpoints
{
    public const string EngineSocket = "/var/run/docker.sock";
    public const string EngineSocketRun = "/run/docker.sock";
    public const string EngineSocketUri = "unix://" + EngineSocket;
    // On a Linux host, for the docker group.
    public const string AgentSocket = "/run/dockyard/agent.sock";

    // In WSL, served to Windows by dockyard-host.
    public const string WslEnginePipe = "dockyard_linux";
    public const string WslAgentPipe = "dockyard_linux_agent";
    public const string WslEngineHost = "npipe:////./pipe/" + WslEnginePipe;
    public const string WslAgentHost = "npipe:////./pipe/" + WslAgentPipe;
    public const int WslEnginePort = VsockPorts.Docker;

    // On the Mac dockyard-host serves the agent next to its control socket: <dir of docker.sock>/run/agent.sock.
    public const string MacRunDirectory = "run";
    public const string MacAgentSocketName = "agent.sock";
    public const string MacEngineSocketName = "docker.sock";
    public static string MacAgentSocket(string engineSocket) =>
        $"{engineSocket[..engineSocket.LastIndexOf('/')]}/{MacRunDirectory}/{MacAgentSocketName}";
}
