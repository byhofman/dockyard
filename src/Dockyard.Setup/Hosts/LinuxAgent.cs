using System.Runtime.Versioning;
using System.Security.Cryptography;
using Dockyard.Core;

namespace Dockyard.Hosts;

// The agent setup put next to the system's dockerd, replaced by this copy's when they differ. The system's dockerd reads
// nothing of Dockyard's at start, so EngineRestartRule's answer here is the agent alone: setup-linux.sh restarts its
// service while docker runs, and leaves it to start with docker otherwise.
[SupportedOSPlatform("linux")]
sealed class LinuxAgent(LinuxRoot root)
{
    public const string Installed = "/usr/local/lib/dockyard/dockyard-agent";

    public async Task Update(Action<string> log)
    {
        var dir = Path.Combine(Path.GetTempPath(), $"dockyard-{Guid.NewGuid():N}");
        try
        {
            await Update(log, await GuestBundle.ExtractAgent(dir), Installed);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    // An install without an agent (no bundle, or setup never put one there) is left to setup.
    internal async Task Update(Action<string> log, string? incoming, string installed)
    {
        if (incoming is null || !File.Exists(installed) || await Hash(incoming) == await Hash(installed)) return;
        // Root reads it through a path a normal user's temp folder may keep from it otherwise.
        File.SetUnixFileMode(Path.GetDirectoryName(incoming)!, (UnixFileMode)0b111_101_101);
        await root.RunSetup(log, "agent", "", incoming);
        log("Dockyard's agent is up to date");
    }

    static async Task<string> Hash(string file)
    {
        await using var stream = File.OpenRead(file);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream));
    }
}
