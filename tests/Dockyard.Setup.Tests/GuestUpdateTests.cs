using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Dockyard.Core;
using Dockyard.Hosts;
using Dockyard.Shared;

namespace Dockyard.Setup.Tests;

// What WslDistro.ApplyGuest does to a running engine when a bundle brings a new start script, a new agent, or nothing new.
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
[Trait("Kind", "Unit")]
[Trait("Kind", "Integration")]
[Trait("Component", "EngineUpdate")]
[Trait("Component", "Hosts.Windows")]
public sealed class GuestUpdateTests
{
    const string Init = "/usr/local/sbin/dockyard-init";
    internal const string NewInit = "#!/bin/sh\necho new\n";
    const string NewWslConf = "[boot]\nsystemd=false\n";

    internal static byte[] Bundle()
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Fastest, leaveOpen: true))
        using (var tar = new TarWriter(gzip, TarEntryFormat.Pax))
        {
            foreach (var (name, text) in new[] { ("usr/local/sbin/dockyard-init", NewInit), ("usr/local/sbin/dockyard-agent", "agent v2"), ("etc/wsl.conf", NewWslConf) })
                tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, name) { DataStream = new MemoryStream(Encoding.UTF8.GetBytes(text)) });
        }
        return output.ToArray();
    }

    static string Sha(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    static string Sha(string text) => Sha(Encoding.UTF8.GetBytes(text));
    internal static string StartedWith(string init) => $"{WslPaths.EngineRuns}\n{Sha(init)}  {Init}\n{Sha(NewWslConf)}  /etc/wsl.conf\n";

    static async Task<(GuestRestart Restart, FakeRunner Runner, List<string> Log)> Apply(byte[] bundle, string marker, string started)
    {
        var runner = new FakeRunner().Returns(marker).Returns(started).Returns("/mnt/c/guest.tar.gz\n");
        List<string> log = [];
        var restart = await new WslDistro(runner).ApplyGuest(new MemoryStream(bundle), new SemVer(0, 16, 0), log.Add);
        return (restart, runner, log);
    }

    [Fact]
    public async Task A_new_start_script_restarts_the_running_engine_and_says_why()
    {
        var (restart, runner, log) = await Apply(Bundle(), "old", StartedWith("#!/bin/sh\necho old\n"));

        Assert.Equal(GuestRestart.Engine, restart);
        Assert.Equal("wsl.exe -d dockyard -u root -e sh -c " + WslPaths.EngineStartedScript, runner.Commands[1]);
        var extract = Assert.Single(runner.Commands, c => c.Contains("tar -xzf"));
        Assert.DoesNotContain("kill", extract);
        Assert.Contains("The Linux engine restarts to load Dockyard's new start script; containers come back per their restart policy", log);
    }

    [Fact]
    public async Task A_new_agent_alone_restarts_only_the_agent()
    {
        var (restart, runner, log) = await Apply(Bundle(), "old", StartedWith(NewInit));

        Assert.Equal(GuestRestart.Agent, restart);
        var extract = Assert.Single(runner.Commands, c => c.Contains("tar -xzf"));
        Assert.StartsWith("wsl.exe -d dockyard -u root -e sh -c ", extract);
        Assert.EndsWith("{ pid=$(pidof dockyard-agent) && kill -KILL $pid; true; }", extract);
        Assert.DoesNotContain(log, l => l.Contains("restarts", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_engine_that_does_not_run_is_not_restarted_and_gets_the_new_files()
    {
        var (restart, runner, log) = await Apply(Bundle(), "old", "");

        Assert.Equal(GuestRestart.None, restart);
        var extract = Assert.Single(runner.Commands, c => c.Contains("tar -xzf"));
        Assert.DoesNotContain("kill", extract);
        Assert.Equal(["Linux engine: Dockyard's part is up to date"], log);
    }

    [Fact]
    public async Task A_bundle_already_in_place_and_started_with_changes_nothing()
    {
        var bundle = Bundle();
        var (restart, runner, log) = await Apply(bundle, Sha(bundle) + "\n", StartedWith(NewInit));

        Assert.Equal(GuestRestart.None, restart);
        Assert.DoesNotContain(runner.Commands, c => c.Contains("tar -xzf"));
        Assert.Empty(log);
    }

    [Fact]
    public async Task The_engine_release_is_recorded_in_the_distro_whether_its_files_changed_or_not()
    {
        var bundle = Bundle();
        foreach (var marker in new[] { "old", Sha(bundle) + "\n" })
        {
            var (_, runner, _) = await Apply(bundle, marker, StartedWith(NewInit));

            var record = Assert.Single(runner.Commands, c => c.Contains("/etc/dockyard-release"));
            Assert.Contains("sed -i 's/^VERSION=.*/VERSION=0.16.0/' /etc/dockyard-release", record);
            Assert.DoesNotContain("DOCKER_VERSION", record);
        }
    }

    // An earlier setup unpacked the bundle without restarting the engine, which still runs the start script from before.
    [Fact]
    public async Task An_engine_still_on_an_older_start_script_restarts_even_when_the_files_are_in_place()
    {
        var bundle = Bundle();
        var (restart, runner, _) = await Apply(bundle, Sha(bundle) + "\n", WslPaths.EngineRuns + "\n");

        Assert.Equal(GuestRestart.Engine, restart);
        Assert.DoesNotContain(runner.Commands, c => c.Contains("tar -xzf"));
    }

    [Fact]
    public async Task Restarting_stops_the_engine_ends_the_distro_and_starts_it_again()
    {
        if (!OperatingSystem.IsWindows()) return;
        var name = $"dockyard-host-test-{Guid.NewGuid():N}";
        List<HostRequest> asked = [];
        using var stop = new CancellationTokenSource();
        _ = HostPipe.Serve(r =>
        {
            lock (asked) asked.Add(r);
            return Task.FromResult(r == HostRequest.Attach ? HostPipe.Running : HostPipe.Ok);
        }, stop.Token, name);
        for (var i = 0; i < 50 && !HostPipe.Listens(name); i++) await Task.Delay(20, TestContext.Current.CancellationToken);
        var runner = new FakeRunner();
        var engine = new WslEngine(new WslDistro(runner), new PinnedDownloads(Downloads.NewClient()), name);

        await engine.Apply(GuestRestart.Agent);
        await engine.Apply(GuestRestart.None);
        Assert.Empty(asked);
        Assert.Empty(runner.Commands);

        await engine.Apply(GuestRestart.Engine);
        stop.Cancel();

        Assert.Equal([HostRequest.Stop, HostRequest.Attach], asked);
        Assert.Equal(["wsl.exe -d dockyard -u root -e sh -c " + WslPaths.StopEngineScript, "wsl.exe --terminate dockyard"], runner.Commands);
    }
}
