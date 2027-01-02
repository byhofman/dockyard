using System.Text.Json.Nodes;

namespace Dockyard.Core;

// Homebrew, run as the user like every brew command has to be.
sealed class Homebrew(ICommandRunner runner, string? prefix = null) : IPackageManager
{
    public static readonly string[] Prefixes = ["/opt/homebrew", "/usr/local"];

    public static string? FindPrefix() => Prefixes.FirstOrDefault(p => File.Exists(Path.Combine(p, "bin", "brew")));

    readonly string? prefix = prefix ?? FindPrefix();

    public string Name => "Homebrew";
    public string? Prefix => prefix;
    string Brew => Path.Combine(prefix!, "bin", "brew");
    public string? Bin(CliTool tool) => prefix is null ? null : Path.Combine(prefix, "bin", tool.Command);
    // Where its docker-compose and docker-buildx formulae put their plugins for the docker CLI to find.
    public string? CliPlugins => prefix is null ? null : Path.Combine(prefix, "lib", "docker", "cli-plugins");

    public bool CanChoose(CliTool tool) => false;

    public Task<bool> IsAvailable() => Task.FromResult(prefix is not null);

    public async Task<SemVer?> Installed(CliTool tool) =>
        prefix is not null && Directory.Exists(Path.Combine(prefix, "Cellar", tool.Brew)) && File.Exists(Bin(tool))
            ? await ExeVersions.Of(Bin(tool)!, async () => (await runner.Run(Bin(tool)!, tool.VersionArgs)).Output)
            : null;

    public async Task<SemVer?> Available(CliTool tool)
    {
        var r = await runner.Run(Brew, "info", "--json=v2", tool.Brew);
        return r.ExitCode == 0 ? StableVersion(r.Output) : null;
    }

    public async Task Install(Action<string> log, CliTool tool)
    {
        log($"{tool.Title}: brew install {tool.Brew}");
        // brew install upgrades a formula that is already there.
        var r = await runner.Run(Brew, "install", tool.Brew);
        if (r.ExitCode != 0) throw new InvalidOperationException($"brew could not install {tool.Brew}: {(r.Error + r.Output).Trim().Split('\n').Last()}");
    }

    public async Task Remove(Action<string> log, CliTool tool)
    {
        if (await Installed(tool) is null) return;
        var r = await runner.Run(Brew, "uninstall", tool.Brew);
        if (r.ExitCode != 0) throw new InvalidOperationException($"brew could not remove {tool.Brew}: {(r.Error + r.Output).Trim().Split('\n').Last()}");
        log($"Removed {tool.Title} (brew {tool.Brew})");
    }

    internal static SemVer? StableVersion(string json)
    {
        try
        {
            return SemVer.FindPlain(JsonNode.Parse(json)?["formulae"]?[0]?["versions"]?["stable"]?.GetValue<string>());
        }
        catch (System.Text.Json.JsonException) { return null; }
    }
}
