using System.Runtime.Versioning;
using Dockyard.Core;

namespace Dockyard.Hosts;

// For a Windows without winget: changing the tools takes the administrator step.
[SupportedOSPlatform("windows")]
sealed class WindowsDockyardSource(ComponentReleases releases, PinnedDownloads pinned) : WindowsDockyardTools
{
    public override Task Install(Action<string> log, CliTool tool, SemVer? version) => WindowsSetup.MachineComponent(releases, pinned, log, tool.Id, installed: true);
    public override Task Remove(Action<string> log, CliTool tool) => WindowsSetup.MachineComponent(releases, pinned, log, tool.Id, installed: false);
}
