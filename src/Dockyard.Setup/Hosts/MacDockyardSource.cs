using System.Runtime.Versioning;
using Dockyard.Core;

namespace Dockyard.Hosts;

// The Dockyard source on a Mac without Homebrew: the CLI and the other tools in ~/.dockyard/bin, the plugins in
// docker's cli-plugins folder ($DOCKER_CONFIG/cli-plugins, by default ~/.docker/cli-plugins).
[SupportedOSPlatform("macos")]
sealed class MacDockyardSource(ICommandRunner runner, MacComponents parts) : IDockyardSource
{
    static string? Plugin(CliTool tool) => tool == Tools.Compose || tool == Tools.Buildx ? Path.Combine(MacLayout.PluginDir, tool.Command) : null;
    static string File(CliTool tool) => Plugin(tool) ?? Path.Combine(MacLayout.BinDir, tool.Command);

    // Dockyard's are plain files; a link in the plugin folder is another Docker app's.
    public async Task<SemVer?> Installed(CliTool tool) =>
        System.IO.File.Exists(File(tool)) && new FileInfo(File(tool)).LinkTarget is null
            ? await ExeVersions.Of(File(tool), async () => (await runner.Run(File(tool), tool.VersionArgs)).Output)
            : null;

    public Release? Pinned(CliTool tool) => tool.Id switch
    {
        Component.DockerCli => MacReleases.Cli,
        Component.Compose => MacReleases.Compose,
        Component.Buildx => MacReleases.Buildx,
        _ => Tools.Pinned(tool),
    };

    public bool CanChoose(CliTool tool) => PublishedVersions.Has(tool);

    public async Task Install(Action<string> log, CliTool tool, SemVer? version)
    {
        if (tool == Tools.Docker) await parts.InstallCli(log, MacReleases.Cli);
        else if (Plugin(tool) is not null) await parts.InstallPlugin(log, tool, Pinned(tool)!, version);
        else
        {
            Directory.CreateDirectory(MacLayout.BinDir);
            var release = await parts.Downloader.Tool(tool, Tools.Pinned(tool), version, File(tool));
            log($"{tool.Command} {release.Tag} in {MacLayout.BinDir}");
        }
    }

    public Task Remove(Action<string> log, CliTool tool)
    {
        if (Plugin(tool) is not null) MacComponents.RemovePlugin(tool.Command);
        else System.IO.File.Delete(File(tool));
        log($"Removed the Dockyard source's {tool.Command}");
        return Task.CompletedTask;
    }
}
