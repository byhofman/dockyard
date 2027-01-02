using System.Runtime.Versioning;

namespace Dockyard.Core;

// What the Dockyard source holds on Windows, in Program Files\Docker, for both sides of the administrator step: the
// unelevated side compares against it and the elevated side installs it.
[SupportedOSPlatform("windows")]
abstract class WindowsDockyardTools : IDockyardSource
{
    public Task<SemVer?> Installed(CliTool tool) => WindowsVersions.Installed(tool.Id);

    public Release? Pinned(CliTool tool) => tool.Id switch
    {
        Component.DockerCli => DockerReleases.WindowsDocker,
        Component.Compose => DockerReleases.WindowsCompose,
        Component.Buildx => DockerReleases.WindowsBuildx,
        _ => Tools.Pinned(tool),
    };

    public bool CanChoose(CliTool tool) => PublishedVersions.Has(tool);

    public abstract Task Install(Action<string> log, CliTool tool, SemVer? version);
    public abstract Task Remove(Action<string> log, CliTool tool);
}
