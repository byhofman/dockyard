using Dockyard.Hosts;

namespace Dockyard.Setup.Tests;

// #404 on Linux: the new copy's agent replaces the one setup installed, through setup-linux.sh's agent step, which
// restarts it only while docker runs.
[System.Runtime.Versioning.SupportedOSPlatform("linux")]
[Trait("Kind", "Unit")]
[Trait("Component", "Hosts.Linux")]
public sealed class LinuxAgentTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("dy-agent").FullName;

    public void Dispose() => Directory.Delete(dir, recursive: true);

    string File(string name, string text)
    {
        var path = Path.Combine(dir, name);
        System.IO.File.WriteAllText(path, text);
        return path;
    }

    async Task<(FakeRunner Runner, List<string> Log)> Update(string? incoming, string installed)
    {
        var runner = new FakeRunner();
        List<string> log = [];
        await new LinuxAgent(new LinuxRoot(runner)).Update(log.Add, incoming, installed);
        return (runner, log);
    }

    [Fact]
    public async Task A_different_agent_is_put_in_place_by_the_agent_step()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "the Linux host's agent");
        var incoming = File("new-agent", "agent v2");

        var (runner, log) = await Update(incoming, File("installed-agent", "agent v1"));

        var step = Assert.Single(runner.Commands, c => c.Contains("dockyard-setup-"));
        Assert.EndsWith($" agent  {incoming}", step);
        Assert.Contains("Dockyard's agent is up to date", log);
    }

    [Fact]
    public async Task The_same_agent_no_agent_here_or_none_installed_changes_nothing()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "the Linux host's agent");
        var same = File("installed-agent", "agent v1");

        Assert.Empty((await Update(File("new-agent", "agent v1"), same)).Runner.Commands);
        Assert.Empty((await Update(null, same)).Runner.Commands);
        Assert.Empty((await Update(File("other-agent", "agent v2"), Path.Combine(dir, "missing"))).Runner.Commands);
    }

    [Fact]
    public void The_agent_step_installs_the_agent_alone()
    {
        using var stream = typeof(LinuxHost).Assembly.GetManifestResourceStream("setup-linux.sh");
        var script = new StreamReader(stream!).ReadToEnd().ReplaceLineEndings("\n");
        Assert.Contains("\n  agent) install_agent ;;\n", script);
        Assert.Contains("if systemctl is-active --quiet docker.service; then systemctl restart dockyard-host.service; fi", script);
    }
}
