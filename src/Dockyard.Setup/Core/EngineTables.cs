using System.Runtime.Versioning;
using Dockyard.Engine;

namespace Dockyard.Core;

// The engines Dockyard runs on each system, with the docker context and the endpoint that reach each.
static class EngineTables
{
    public const string MacContext = "dockyard";
    public static string MacDataDir => Path.Combine(Paths.UserProfile, ".dockyard");
    public static string MacSocket => Path.Combine(MacDataDir, EngineEndpoints.MacEngineSocketName);

    [SupportedOSPlatform("windows")]
    public static IReadOnlyList<EngineInfo> Windows { get; } =
    [
        new(EngineId.Linux, "Linux", "Linux containers", $"WSL distro '{WslDistro.DefaultName}'", Paths.LinuxContext, Paths.LinuxHost, Component.LinuxEngine),
        new(EngineId.Windows, "Windows", "Windows containers", "ltsc2025 · process isolation", Paths.WindowsContext, Paths.WindowsHost, Component.Engine),
    ];

    public static IReadOnlyList<EngineInfo> Mac { get; } =
        [new(EngineId.Linux, "Linux", "Linux containers", "Dockyard VM (Virtualization.framework)", MacContext, "unix://" + MacSocket, Component.LinuxEngine)];

    public static IReadOnlyList<EngineInfo> Linux { get; } =
        [new(EngineId.Linux, "Linux", "Docker Engine", "system dockerd, started on demand", "default", EngineEndpoints.EngineSocketUri)];

    public static IReadOnlyList<EngineInfo> ThisMachine =>
        OperatingSystem.IsWindows() ? Windows
        : OperatingSystem.IsMacOS() ? Mac
        : OperatingSystem.IsLinux() ? Linux
        : [];
}
