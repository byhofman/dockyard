namespace Dockyard.Core;

// When an update restarts the Linux engine, and when only its agent. A file the engine reads only when it starts takes
// effect by restarting the engine; the agent is brought back on its new binary without stopping a container.
static class EngineRestartRule
{
    // The guest bundle's files that are read only when the engine starts, with what they are to the person waiting. The
    // engine's own dockyard-init records their hashes in WslPaths.StartedRecord as it starts.
    public static readonly IReadOnlyList<(string Path, string What)> StartTimeFiles =
    [
        ("/usr/local/sbin/dockyard-init", "Dockyard's new start script"),
        ("/etc/wsl.conf", "Dockyard's new WSL settings"),
    ];

    public const string Consequence = "containers come back per their restart policy";

    public static GuestRestart For(bool engineRuns, bool startTimeChanged, bool agentChanged) =>
        !engineRuns ? GuestRestart.None
        : startTimeChanged ? GuestRestart.Engine
        : agentChanged ? GuestRestart.Agent
        : GuestRestart.None;

    // The start-time files whose incoming hash is not the one the running engine started with. An engine that recorded
    // nothing was started by a dockyard-init from before the record, so every one of them counts as changed.
    public static IReadOnlyList<string> ChangedSinceStart(IReadOnlyDictionary<string, string> incoming, string? started)
    {
        var recorded = started is null ? null : Hashes(started);
        return [.. StartTimeFiles.Select(f => f.Path)
            .Where(path => incoming.ContainsKey(path) && (recorded is null || !recorded.TryGetValue(path, out var hash) || hash != incoming[path]))];
    }

    // sha256sum's output: "<hash>  <path>" per line.
    public static Dictionary<string, string> Hashes(string sha256sum) =>
        sha256sum.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries))
            .Where(parts => parts.Length == 2)
            .ToDictionary(parts => parts[1].TrimStart('*'), parts => parts[0].ToLowerInvariant(), StringComparer.Ordinal);

    public static string EngineReason(IEnumerable<string> changed)
    {
        var what = StartTimeFiles.Where(f => changed.Contains(f.Path)).Select(f => f.What).ToList();
        return $"The Linux engine restarts to load {(what.Count == 0 ? "Dockyard's new start script" : string.Join(" and ", what))}; {Consequence}";
    }

    // The Mac's VM boots one root image that holds everything, the agent too: a new one is start-time as a whole.
    public static GuestRestart ForImage(string? installedRelease, string? bundledRelease, bool engineRuns) =>
        For(engineRuns, startTimeChanged: installedRelease is not null && bundledRelease is not null && installedRelease != bundledRelease, agentChanged: false);

    public const string ImageReason = "The Linux engine restarts to boot Dockyard's new VM image; " + Consequence;
}
