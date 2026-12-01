namespace Dockyard.Shared;

// The Linux engine in WSL as Windows reaches it: shared by Dockyard.Setup, which sets it up, and dockyard-host, which keeps it
// running and carries Windows' traffic to it.
static class WslPaths
{
    public const string DistroName = "dockyard";
    public const string InitPath = "/usr/local/sbin/dockyard-init";
    public static readonly string EngineTokenFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Dockyard", "engine.token");
}
