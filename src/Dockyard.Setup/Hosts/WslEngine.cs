using System.Diagnostics;
using System.Runtime.Versioning;
using Dockyard.Core;
using Dockyard.Shared;

namespace Dockyard.Hosts;

// The Linux engine in the WSL distro. Setup puts it in place; dockyard-host keeps it running and carries Windows'
// traffic to it, so the engine stays up and reachable whether the tray or the dashboard runs or not.
[SupportedOSPlatform("windows")]
sealed class WslEngine(WslDistro distro, PinnedDownloads pinned, string? hostPipe = null)
{
    static readonly TimeSpan Quick = TimeSpan.FromSeconds(5);

    public bool IsRunning() => HostPipe.Ask(HostRequest.Status, Quick, hostPipe).GetAwaiter().GetResult() == HostPipe.Running;

    // Only dockyard-host's pipes reach the engine; an engine that already runs gets them without being started again.
    public async Task<bool> RelayToEngine() => await EnsureHost(hostPipe) && await HostPipe.Ask(HostRequest.Attach, TimeSpan.FromSeconds(30), hostPipe) == HostPipe.Running;

    public async Task Start()
    {
        if (await RelayToEngine()) return;
        await UserSetup.ApplyGuest(distro, _ => { });
        if (!await EnsureHost(hostPipe)) throw new InvalidOperationException($"{Paths.HostExe} is not installed or does not start; run dockyard setup again");
        if (HostPipe.Failure(await HostPipe.Ask(HostRequest.Start, TimeSpan.FromSeconds(120), hostPipe)) is { } failure) throw new InvalidOperationException(failure);
    }

    // Without dockyard-host nothing keeps the engine running, so there is nothing to stop.
    public async Task Stop()
    {
        if (!HostPipe.Listens(hostPipe)) return;
        if (HostPipe.Failure(await HostPipe.Ask(HostRequest.Stop, TimeSpan.FromSeconds(60), hostPipe)) is { } failure) throw new InvalidOperationException($"The Linux engine did not stop: {failure}");
    }

    // What the guest step found: a file the engine reads only as it starts changed, so the running engine stops and starts
    // again. Stopped by dockyard-host and in the distro both, because setup replaces dockyard-host before it gets here.
    public async Task Apply(GuestRestart restart)
    {
        if (restart != GuestRestart.Engine) return;
        await Stop();
        if ((await distro.StopEngine()).ExitCode != 0) throw new InvalidOperationException("The Linux engine did not stop to restart");
        await distro.Terminate();
        await Start();
    }

    public void ReleaseResources() { }

    public static async Task<bool> EnsureHost(string? pipe = null)
    {
        if (HostPipe.Listens(pipe)) return true;
        if (!File.Exists(Paths.HostExe)) return false;
        Process.Start(new ProcessStartInfo(Paths.HostExe) { UseShellExecute = false, CreateNoWindow = true })?.Dispose();
        for (var i = 0; i < 50 && !HostPipe.Listens(pipe); i++) await Task.Delay(100);
        return HostPipe.Listens(pipe);
    }

    public async Task ApplyEngineConfiguration(Action<string> log)
    {
        var running = IsRunning();
        if (running) await Stop();
        await UserSetup.WriteEngineConfig(distro, log);
        if (running) await Start();
    }

    public async Task Update(Action<string> log, Release release)
    {
        var dir = Path.Combine(Path.GetTempPath(), $"dockyard-{Guid.NewGuid():N}");
        var plugins = Path.Combine(dir, "plugins");
        Directory.CreateDirectory(plugins);
        try
        {
            log($"Downloading Docker {release.Version} for Linux");
            var tgz = Path.Combine(dir, "docker.tgz");
            await pinned.Download(release, tgz);
            foreach (var (plugin, file) in new[] { (DockerReleases.LinuxCompose, "docker-compose"), (DockerReleases.LinuxBuildx, "docker-buildx") })
            {
                await pinned.Download(plugin, Path.Combine(plugins, file));
                log($"{file} {plugin.Tag}");
            }

            var wasRunning = IsRunning();
            if (wasRunning) await Stop();
            log(await distro.Update(tgz, plugins));
            if (wasRunning) await Start();
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    }
}
