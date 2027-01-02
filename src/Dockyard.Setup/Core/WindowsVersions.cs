using System.Diagnostics;
using System.Runtime.Versioning;

namespace Dockyard.Core;

// What is installed of each component on Windows, and the release an update would bring.
[SupportedOSPlatform("windows")]
static class WindowsVersions
{
    public static async Task<SemVer?> Installed(Component c) => c switch
    {
        Component.DockyardCli => File.Exists(Paths.DockyardCliExe) ? SemVer.Find(FileVersionInfo.GetVersionInfo(Paths.DockyardCliExe).ProductVersion) : null,
        Component.Engine => File.Exists(Paths.DockerdExe) ? await ExeVersions.Of(Paths.DockerdExe, async () => await Shell.Check(Paths.DockerdExe, "--version")) : null,
        Component.DockerCli => File.Exists(Paths.DockerExe) ? await ExeVersions.Of(Paths.DockerExe, async () => (await Shell.Run(Paths.DockerExe, "--version")).Output) : null,
        Component.Dashboard => File.Exists(Paths.DashboardExe) ? SemVer.Find(FileVersionInfo.GetVersionInfo(Paths.DashboardExe).ProductVersion) : null,
        Component.Compose => await PluginVersion("docker-compose.exe", "version", "--short"),
        Component.Buildx => await PluginVersion("docker-buildx.exe", "version"),
        Component.Kind or Component.Kubectl or Component.Helm => await OwnToolVersion(Tools.Find(c)!),
        Component.LinuxEngine => Settings.Load().RemovedComponents.Contains(ComponentIds.Name(Component.LinuxEngine)) ? null : await new WslDistro(ProcessRunner.Instance).DockerVersion(),
        Component.DockyardEngine => Settings.Load().RemovedComponents.Contains(ComponentIds.Name(Component.LinuxEngine)) ? null : await new WslDistro(ProcessRunner.Instance).EngineVersion(),
        // Setup runs from a download and can be newer than what is installed, so not this process's own version.
        Component.Tray => File.Exists(Paths.AppExe) ? SemVer.Find(FileVersionInfo.GetVersionInfo(Paths.AppExe).ProductVersion) : null,
        _ => null,
    };

    static (string Component, string Pattern)? Asset(Component c) => c switch
    {
        Component.DockyardCli => (ComponentIndex.CliComponent, ComponentIndex.CliAssetPattern),
        Component.Dashboard => (ComponentIndex.DashboardComponent, ComponentIndex.DashboardZipPattern),
        Component.DockyardEngine => (ComponentIndex.EngineComponent, ComponentIndex.GuestAsset),
        Component.Tray => (ComponentIndex.TrayComponent, ComponentIndex.TrayZipPattern),
        _ => null,
    };

    public static async Task<bool> Has(ComponentReleases releases, Component c, SemVer version) => Asset(c) is var (name, pattern) && await releases.HasRelease(name, version, pattern);

    public static async Task<Release?> Latest(ComponentReleases releases, Component c) => c switch
    {
        Component.Engine or Component.DockerCli => DockerReleases.WindowsDocker,
        Component.Compose => DockerReleases.WindowsCompose,
        Component.Buildx => DockerReleases.WindowsBuildx,
        Component.LinuxEngine => DockerReleases.LinuxDocker,
        Component.Kind or Component.Kubectl or Component.Helm => Tools.Pinned(Tools.Find(c)!),
        _ => Asset(c) is var (name, pattern) ? await releases.LatestComponentAsset(name, pattern) : null,
    };

    static async Task<SemVer?> OwnToolVersion(CliTool tool) =>
        File.Exists(Paths.ToolExe(tool)) ? await ExeVersions.Of(Paths.ToolExe(tool), async () => (await Shell.Run(Paths.ToolExe(tool), tool.VersionArgs)).Output) : null;

    static async Task<SemVer?> PluginVersion(string exe, params string[] args)
    {
        var path = Path.Combine(Paths.PluginDir, exe);
        return File.Exists(path) ? await ExeVersions.Of(path, async () => (await Shell.Run(path, args)).Output) : null;
    }
}
