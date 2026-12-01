namespace Dockyard.Hosts;

public enum EngineId { Linux, Windows }

// The names engines go by on the command line, in setting keys and in their daemon.json file names.
public static class EngineIds
{
    public static string Name(EngineId engine) => engine == EngineId.Windows ? "win" : "linux";

    public static EngineId? Parse(string? name) => name switch
    {
        "linux" => EngineId.Linux,
        "win" => EngineId.Windows,
        _ => null,
    };

    // Which of Dockyard's engines a docker context reaches on this computer, or null for another engine. Off Windows the
    // default context is Dockyard's engine too: the system's dockerd on Linux, the linked socket on macOS.
    public static EngineId? ForContext(string context) =>
        ThisMachine.FirstOrDefault(e => e.Context == context)?.Engine
        ?? (context == "default" && !OperatingSystem.IsWindows() ? EngineId.Linux : null);

    // The context that reaches the engine on this computer.
    public static string? Context(EngineId engine) => ThisMachine.FirstOrDefault(e => e.Engine == engine)?.Context;

    static IReadOnlyList<EngineInfo> ThisMachine =>
        OperatingSystem.IsWindows() ? WindowsHost.EngineTable
        : OperatingSystem.IsMacOS() ? MacHost.EngineTable
        : OperatingSystem.IsLinux() ? LinuxHost.EngineTable
        : [];
}
