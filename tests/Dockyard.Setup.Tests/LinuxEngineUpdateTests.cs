using Dockyard.Core;
using Dockyard.Hosts;
using Dockyard.Shared;

namespace Dockyard.Setup.Tests;

// #405: replacing Docker in the distro stops a running engine first and starts it again, whether dockyard-host is up or,
// as in setup, which replaces it before the user step, not.
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
[Trait("Kind", "Unit")]
[Trait("Component", "Hosts.Linux")]
public sealed class LinuxEngineUpdateTests
{
    static (WslEngine Engine, FakeDistro Distro, FakeHostPipe Host) Engine()
    {
        var distro = new FakeDistro();
        var host = new FakeHostPipe(distro);
        return (new WslEngine(new WslDistro(distro), new PinnedDownloads(Downloads.NewClient()), host.Pipe, host.Launch), distro, host);
    }

    [Fact]
    public async Task A_running_engine_without_dockyard_host_is_stopped_updated_and_started_again()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the WSL engine is Windows'");
        var (engine, distro, host) = Engine();
        using (host)
        {
            List<string> log = [];

            await engine.Replace(log.Add, @"C:\temp\docker.tgz", @"C:\temp\plugins");

            Assert.Contains("Docker 29.1.2", log);
            var update = distro.Commands.FindIndex(c => c.Contains(WslDistro.UpdatePath));
            Assert.True(distro.Commands.FindIndex(c => c.Contains(WslPaths.StopEngineScript)) is var stopped and >= 0 && stopped < update, "dockerd was not stopped before dockyard-update");
            Assert.Contains(HostRequest.Attach, host.Asked);
            Assert.True(distro.DockerdRuns);
        }
    }

    [Fact]
    public async Task A_running_engine_with_dockyard_host_is_stopped_through_it_too()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the WSL engine is Windows'");
        var (engine, distro, host) = Engine();
        using (host)
        {
            await host.Launch(host.Pipe);

            await engine.Replace(_ => { }, @"C:\temp\docker.tgz", @"C:\temp\plugins");

            Assert.Equal([HostRequest.Stop, HostRequest.Attach], host.Asked);
            Assert.True(distro.DockerdRuns);
        }
    }

    [Fact]
    public async Task An_engine_that_does_not_run_is_updated_and_left_stopped_without_booting_the_distro()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the WSL engine is Windows'");
        var (engine, distro, host) = Engine();
        using (host)
        {
            distro.Booted = false;
            distro.DockerdRuns = false;

            await engine.Replace(_ => { }, @"C:\temp\docker.tgz", @"C:\temp\plugins");

            Assert.DoesNotContain(distro.Commands, c => c.EndsWith("pidof dockerd", StringComparison.Ordinal));
            Assert.DoesNotContain(distro.Commands, c => c.Contains(WslPaths.StopEngineScript));
            Assert.Equal(0, host.Launched);
            Assert.False(distro.DockerdRuns);
        }
    }
}
