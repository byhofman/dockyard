using System.Runtime.Versioning;
using Dockyard.Core;

namespace Dockyard.Hosts;

// The Dockyard source's tools in /usr/local/bin, where every shell finds them, each with a marker in /etc/dockyard: one without
// a marker is someone else's and stays as it is.
[SupportedOSPlatform("linux")]
sealed class LinuxDockyardSource(ICommandRunner runner, LinuxRoot root, PinnedDownloads downloader) : IDockyardSource
{
    public static string Bin(CliTool tool) => $"/usr/local/bin/{tool.Command}";
    public static string Marker(CliTool tool) => $"/etc/dockyard/{tool.Command}";

    public async Task<SemVer?> Installed(CliTool tool) =>
        File.Exists(Marker(tool)) && File.Exists(Bin(tool)) ? await ExeVersions.Of(Bin(tool), async () => (await runner.Run(Bin(tool), tool.VersionArgs)).Output) : null;

    public Release? Pinned(CliTool tool) => Tools.Pinned(tool);

    public bool CanChoose(CliTool tool) => PublishedVersions.Has(tool);

    public async Task Install(Action<string> log, CliTool tool, SemVer? version)
    {
        var dir = Directory.CreateTempSubdirectory("dockyard-tool").FullName;
        try
        {
            var file = Path.Combine(dir, tool.Command);
            await downloader.Tool(tool, Tools.Pinned(tool), version, file);
            // Root reads it through a path a normal user's temp folder may keep from it otherwise.
            File.SetUnixFileMode(dir, (UnixFileMode)0b111_101_101);
            await root.RunSetup(log, "add-bin", tool.Command, file);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    public Task Remove(Action<string> log, CliTool tool) => root.RunSetup(log, "remove-bin", tool.Command);
}
