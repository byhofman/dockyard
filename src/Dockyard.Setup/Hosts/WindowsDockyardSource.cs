using System.Runtime.Versioning;
using Dockyard.Core;

namespace Dockyard.Hosts;

// What the Dockyard source holds on Windows, in Program Files\Docker, for both sides of the administrator step: the
// unelevated side compares against it and the elevated side installs it.
[SupportedOSPlatform("windows")]
abstract class WindowsDockyardTools : IDockyardSource
{
    public Task<SemVer?> Installed(CliTool tool) => Updates.Installed(tool.Id);

    public Release? Pinned(CliTool tool) => tool.Id switch
    {
        Component.DockerCli => Updates.WindowsDocker,
        Component.Compose => Updates.WindowsCompose,
        Component.Buildx => Updates.WindowsBuildx,
        _ => Tools.Pinned(tool),
    };

    public abstract Task Install(Action<string> log, CliTool tool);
    public abstract Task Remove(Action<string> log, CliTool tool);
}

// For a Windows without winget: changing the tools takes the administrator step.
[SupportedOSPlatform("windows")]
sealed class WindowsDockyardSource(ComponentReleases releases) : WindowsDockyardTools
{
    public override Task Install(Action<string> log, CliTool tool) => WindowsSetup.MachineComponent(releases, log, tool.Id, installed: true);
    public override Task Remove(Action<string> log, CliTool tool) => WindowsSetup.MachineComponent(releases, log, tool.Id, installed: false);
}
