
namespace Dockyard.Core;

// The tools in the administrator step: winget for the whole machine where it may be used and Windows runs what it brings,
// the source Dockyard, in Program Files\Docker, otherwise. Runs elevated.
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
static class MachineTools
{
    sealed class DockyardSource(PinnedDownloads pinned) : WindowsDockyardTools
    {
        public override async Task Install(Action<string> log, CliTool tool, SemVer? version)
        {
            switch (tool.Id)
            {
                case Component.DockerCli: await MachineEngine.UpdateCli(pinned, log, onlyIfNewer: false); break;
                case Component.Compose or Component.Buildx: await MachineApps.UpdatePlugin(pinned, log, tool, version); break;
                default: await MachineApps.InstallTool(pinned, log, tool, version); break;
            }
        }

        public override Task Remove(Action<string> log, CliTool tool)
        {
            switch (tool.Id)
            {
                case Component.DockerCli: MachineEngine.RemoveCli(log); break;
                case Component.Compose or Component.Buildx: MachineApps.RemovePlugin(log, tool.Id); break;
                default: MachineApps.RemoveTool(log, tool); break;
            }
            return Task.CompletedTask;
        }
    }

    public static ToolComponents For(ToolSource source, PinnedDownloads pinned, IReadOnlyDictionary<Component, SemVer> versions) =>
        new(new Winget(ProcessRunner.Instance, MachineApps.ExcludeFromAsr), new DockyardSource(pinned), () => source, Ledger, tool => versions.GetValueOrDefault(tool.Id));

    // In Program Files, next to the tools: winget runs in the administrator step, which may be another account.
    public static ToolLedger Ledger => new(Path.Combine(Paths.AppDir, "package-tools.json"));
}
