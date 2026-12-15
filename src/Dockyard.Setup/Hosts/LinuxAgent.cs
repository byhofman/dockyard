using System.Runtime.Versioning;
using System.Security.Cryptography;
using Dockyard.Core;

namespace Dockyard.Hosts;

// The agent next to the system's dockerd, from the engine's release (its guest bundle), with that release recorded next
// to it. The system's dockerd reads nothing of Dockyard's at start, so EngineRestartRule's answer here is the agent alone:
// setup-linux.sh restarts its service while docker runs, and leaves it to start with docker otherwise.
[SupportedOSPlatform("linux")]
sealed class LinuxAgent(LinuxRoot root)
{
    public const string Installed = "/usr/local/lib/dockyard/dockyard-agent";
    public const string Release = "/usr/local/lib/dockyard/" + EngineRelease.File;

    // An agent from before the release was recorded counts as 0.0.0, so the latest replaces it.
    public static async Task<SemVer?> Version(string installed = Installed, string release = Release) =>
        !File.Exists(installed) ? null
        : File.Exists(release) && EngineRelease.Version(await File.ReadAllTextAsync(release)) is { } version ? version
        : ComponentIndex.Development;

    // The guest bundle's agent, put in place by the agent step unless it is the one there already, from the same release.
    // An install without an agent (setup never put one there) is left to setup.
    public async Task Update(Action<string> log, string bundle, SemVer version, string installed = Installed, string release = Release)
    {
        var dir = Path.Combine(Path.GetTempPath(), $"dockyard-{Guid.NewGuid():N}");
        try
        {
            if (!File.Exists(installed)) return;
            var incoming = await GuestBundle.ExtractAgent(bundle, dir)
                ?? throw new InvalidOperationException($"{Path.GetFileName(bundle)} holds no agent");
            if (await Hash(incoming) == await Hash(installed) && await Version(installed, release) == version) return;
            // Root reads it through a path a normal user's temp folder may keep from it otherwise.
            File.SetUnixFileMode(dir, (UnixFileMode)0b111_101_101);
            await root.RunSetup(log, "agent", "", incoming, version.ToString());
            log($"Dockyard's agent is up to date (engine {version})");
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    static async Task<string> Hash(string file)
    {
        await using var stream = File.OpenRead(file);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream));
    }
}
