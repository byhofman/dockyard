using System.Diagnostics;
using Dockyard.Core;
using Dockyard.Shared;

namespace Dockyard.Setup.Tests;

// The dockyard distro as wsl.exe shows it: whether it runs, whether dockerd runs in it, and dockyard-update refusing a
// running dockerd as the real script does.
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
sealed class FakeDistro : ICommandRunner
{
    public bool Booted { get; set; } = true;
    public bool DockerdRuns { get; set; } = true;
    public List<string> Commands { get; } = [];
    // What /etc/dockyard-guest holds, and what the running engine's dockyard-init recorded as it started.
    public string Marker { get; set; } = "";
    public string Started { get; set; } = "";

    public Task<ShellResult> Run(string file, params string[] args)
    {
        Commands.Add(string.Join(' ', [file, .. args]));
        return Task.FromResult(Answer(args));
    }

    ShellResult Answer(string[] args)
    {
        if (args is ["-l", "--running", "-q"]) return Booted ? new(0, "dockyard\n", "") : new(1, "There are no running distributions.\n", "");
        if (args is ["-d", ..]) Booted = true;
        if (args.Length > 0 && args[^1] == WslDistro.GuestMarker) return new(0, Marker, "");
        if (args.Contains(WslPaths.EngineStartedScript)) return new(0, DockerdRuns ? $"{WslPaths.EngineRuns}\n{Started}" : "", "");
        if (args is ["-l", "-q"]) return new(0, "dockyard\n", "");
        if (args.Contains("pidof") && args[^1] == "dockerd") return new(DockerdRuns ? 0 : 1, DockerdRuns ? "42\n" : "", "");
        if (args.Contains(WslPaths.StopEngineScript))
        {
            DockerdRuns = false;
            return new(0, "", "");
        }
        if (args is ["--terminate", _])
        {
            Booted = false;
            DockerdRuns = false;
            return new(0, "", "");
        }
        if (args.Contains("wslpath")) return new(0, "/mnt/c/" + Path.GetFileName(args[^1]) + "\n", "");
        if (args.Contains(WslDistro.UpdatePath))
            return DockerdRuns ? new(3, "", "dockerd is running; stop the engine first\n") : new(0, "Docker 29.1.2\n", "");
        return new(0, "", "");
    }

    public Process Spawn(string file, params string[] args) => throw new NotSupportedException("Spawn is not faked");
}
