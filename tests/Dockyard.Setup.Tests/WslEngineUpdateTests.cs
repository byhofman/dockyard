using Dockyard.Core;
using Dockyard.Hosts;
using Dockyard.Shared;

namespace Dockyard.Setup.Tests;

// An engine release on Windows: its guest bundle laid over an engine dockyard-host runs, with #402's rule carried out.
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
[Trait("Kind", "Integration")]
[Trait("Component", "EngineUpdate")]
[Trait("Component", "Hosts.Windows")]
public sealed class WslEngineUpdateTests
{
    static async Task<(FakeDistro Distro, FakeHostPipe Host, GuestRestart Restart)> Step(Action<FakeDistro> engine)
    {
        var distro = new FakeDistro { Marker = "old" };
        engine(distro);
        var host = new FakeHostPipe(distro);
        await host.Launch(host.Pipe);
        var wsl = new WslDistro(distro);
        var restart = await wsl.ApplyGuest(new MemoryStream(GuestUpdateTests.Bundle()), new SemVer(0, 16, 0), _ => { });
        await new WslEngine(wsl, new PinnedDownloads(Downloads.NewClient()), host.Pipe, host.Launch).Apply(restart);
        return (distro, host, restart);
    }

    static string Record(string init) => GuestUpdateTests.StartedWith(init)[(WslPaths.EngineRuns.Length + 1)..];

    [Fact]
    public async Task A_new_start_script_restarts_the_running_engine()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the WSL engine is Windows'");
        var (distro, host, restart) = await Step(d => d.Started = Record("#!/bin/sh\necho old\n"));
        using (host)
        {
            Assert.Equal(GuestRestart.Engine, restart);
            Assert.Contains(HostRequest.Stop, host.Asked);
            Assert.Contains(distro.Commands, c => c.Contains(WslPaths.StopEngineScript));
            Assert.Contains("wsl.exe --terminate dockyard", distro.Commands);
            Assert.Equal(HostRequest.Attach, host.Asked[^1]);
            Assert.True(distro.DockerdRuns);
        }
    }

    [Fact]
    public async Task A_new_agent_alone_restarts_only_the_agent()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the WSL engine is Windows'");
        var (distro, host, restart) = await Step(d => d.Started = Record(GuestUpdateTests.NewInit));
        using (host)
        {
            Assert.Equal(GuestRestart.Agent, restart);
            Assert.Contains(distro.Commands, c => c.Contains("tar -xzf") && c.Contains("kill -KILL"));
            Assert.DoesNotContain(distro.Commands, c => c.Contains(WslPaths.StopEngineScript) || c.Contains("--terminate"));
            Assert.Empty(host.Asked);
            Assert.True(distro.DockerdRuns);
        }
    }

    [Fact]
    public async Task An_engine_that_does_not_run_gets_the_files_and_is_left_stopped()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the WSL engine is Windows'");
        var (distro, host, restart) = await Step(d => d.DockerdRuns = false);
        using (host)
        {
            Assert.Equal(GuestRestart.None, restart);
            var extract = Assert.Single(distro.Commands, c => c.Contains("tar -xzf"));
            Assert.DoesNotContain("kill", extract);
            Assert.DoesNotContain(distro.Commands, c => c.Contains(WslPaths.StopEngineScript) || c.Contains("--terminate"));
            Assert.Empty(host.Asked);
            Assert.False(distro.DockerdRuns);
        }
    }
}
