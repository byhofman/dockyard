namespace Dockyard.Shared;

// The Linux engine in WSL as Windows reaches it: shared by Dockyard.Setup, which sets it up, and dockyard-host, which keeps it
// running and carries Windows' traffic to it.
static class WslPaths
{
    public const string DistroName = "dockyard";
    public const string InitPath = "/usr/local/sbin/dockyard-init";
    public static readonly string EngineTokenFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Dockyard", "engine.token");
    // Stopping the Linux engine: dockerd gets SIGTERM and 30 seconds to stop its containers; fails if it is still running.
    public const string StopEngineScript =
        "pid=$(pidof dockerd) || exit 0; kill -TERM $pid; i=0; while pidof dockerd >/dev/null && [ $i -lt 150 ]; do sleep 0.2; i=$((i+1)); done; ! pidof dockerd >/dev/null";
    // Whether the engine runs, and if so the hashes its dockyard-init recorded as it started (EngineRestartRule).
    public const string StartedRecord = "/run/dockyard-started";
    public const string EngineRuns = "running";
    public const string EngineStartedScript =
        "pidof dockerd >/dev/null || exit 0; echo " + EngineRuns + "; cat " + StartedRecord + " 2>/dev/null; true";
}
