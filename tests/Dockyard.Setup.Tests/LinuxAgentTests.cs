using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using Dockyard.Core;
using Dockyard.Hosts;

namespace Dockyard.Setup.Tests;

// An engine release on Linux: the guest bundle's agent replaces the one setup installed, through setup-linux.sh's agent
// step, which records the release and restarts the agent only while docker runs.
[System.Runtime.Versioning.SupportedOSPlatform("linux")]
[Trait("Kind", "Unit")]
[Trait("Component", "Hosts.Linux")]
[Trait("Component", "EngineUpdate")]
public sealed class LinuxAgentTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("dy-agent").FullName;
    static readonly SemVer Incoming = new(0, 16, 0);

    public void Dispose() => Directory.Delete(dir, recursive: true);

    string File(string name, string text)
    {
        var path = Path.Combine(dir, name);
        System.IO.File.WriteAllText(path, text);
        return path;
    }

    string Bundle(string agent)
    {
        var path = Path.Combine(dir, "dockyard-guest-0.16.0-x86_64.tar.gz");
        using var file = System.IO.File.Create(path);
        using var gzip = new GZipStream(file, CompressionLevel.Fastest);
        using var tar = new TarWriter(gzip, TarEntryFormat.Pax);
        tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, "usr/local/sbin/dockyard-agent") { DataStream = new MemoryStream(Encoding.UTF8.GetBytes(agent)) });
        return path;
    }

    async Task<(FakeRunner Runner, List<string> Log)> Update(string bundle, string installed, string release)
    {
        var runner = new FakeRunner();
        List<string> log = [];
        await new LinuxAgent(new LinuxRoot(runner)).Update(log.Add, bundle, Incoming, installed, release);
        return (runner, log);
    }

    [Fact]
    public async Task A_different_agent_is_put_in_place_by_the_agent_step_with_its_release()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "the Linux host's agent");
        var (runner, log) = await Update(Bundle("agent v2"), File("installed-agent", "agent v1"), File("release", "VERSION=0.15.0\n"));

        var step = Assert.Single(runner.Commands, c => c.Contains("dockyard-setup-"));
        Assert.Matches(" agent  \\S+/dockyard-agent 0\\.16\\.0$", step);
        Assert.Contains("Dockyard's agent is up to date (engine 0.16.0)", log);
    }

    [Fact]
    public async Task The_same_agent_from_an_older_release_still_records_the_new_release()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "the Linux host's agent");
        var (runner, _) = await Update(Bundle("agent v1"), File("installed-agent", "agent v1"), File("release", "VERSION=0.15.0\n"));

        Assert.Single(runner.Commands, c => c.Contains("dockyard-setup-"));
    }

    [Fact]
    public async Task The_same_agent_of_the_same_release_or_none_installed_changes_nothing()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "the Linux host's agent");
        var same = File("installed-agent", "agent v1");

        Assert.Empty((await Update(Bundle("agent v1"), same, File("release", "VERSION=0.16.0\n"))).Runner.Commands);
        Assert.Empty((await Update(Bundle("agent v2"), Path.Combine(dir, "missing"), File("release2", "VERSION=0.15.0\n"))).Runner.Commands);
    }

    [Fact]
    public async Task An_agent_without_a_recorded_release_counts_as_0_0_0_and_none_as_not_installed()
    {
        var agent = File("installed-agent", "agent v1");

        Assert.Equal(new SemVer(0, 0, 0), await LinuxAgent.Version(agent, Path.Combine(dir, "missing")));
        Assert.Equal(new SemVer(0, 15, 1), await LinuxAgent.Version(agent, File("release", "VERSION=0.15.1\n")));
        Assert.Null(await LinuxAgent.Version(Path.Combine(dir, "missing"), Path.Combine(dir, "missing")));
    }

    [Fact]
    public void The_agent_step_installs_the_agent_and_records_its_release()
    {
        using var stream = typeof(LinuxHost).Assembly.GetManifestResourceStream("setup-linux.sh");
        var script = new StreamReader(stream!).ReadToEnd().ReplaceLineEndings("\n");
        Assert.Contains("\n  agent) install_agent ;;\n", script);
        Assert.Contains("case \"$action\" in agent) engine_version=\"${4:-}\" ;; install) engine_version=\"${6:-}\" ;; esac", script);
        Assert.Contains("printf 'VERSION=%s\\n' \"$engine_version\" > /usr/local/lib/dockyard/dockyard-release", script);
        Assert.Contains("if systemctl is-active --quiet docker.service; then systemctl restart dockyard-host.service; fi", script);
    }
}
