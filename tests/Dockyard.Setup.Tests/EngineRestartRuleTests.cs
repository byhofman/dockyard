using Dockyard.Core;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "EngineUpdate")]
public sealed class EngineRestartRuleTests
{
    const string Init = "/usr/local/sbin/dockyard-init";
    const string WslConf = "/etc/wsl.conf";

    [Theory]
    [InlineData(true, true, true, "Engine")]
    [InlineData(true, true, false, "Engine")]
    [InlineData(true, false, true, "Agent")]
    [InlineData(true, false, false, "None")]
    [InlineData(false, true, true, "None")]
    [InlineData(false, false, true, "None")]
    public void A_running_engine_restarts_for_a_start_time_file_and_otherwise_only_its_agent(bool runs, bool startTime, bool agent, string expected) =>
        Assert.Equal(Enum.Parse<GuestRestart>(expected), EngineRestartRule.For(runs, startTime, agent));

    static readonly Dictionary<string, string> Incoming = new()
    {
        [Init] = "aa",
        [WslConf] = "bb",
        ["/usr/local/sbin/dockyard-agent"] = "cc",
    };

    [Fact]
    public void Only_start_time_files_that_differ_from_what_the_engine_started_with_count()
    {
        Assert.Empty(EngineRestartRule.ChangedSinceStart(Incoming, $"aa  {Init}\nbb  {WslConf}\n"));
        Assert.Equal([Init], EngineRestartRule.ChangedSinceStart(Incoming, $"a0  {Init}\nbb  {WslConf}\n"));
        Assert.Equal([WslConf], EngineRestartRule.ChangedSinceStart(Incoming, $"aa  {Init}\n"));
    }

    [Fact]
    public void An_engine_that_recorded_nothing_counts_every_start_time_file_as_changed() =>
        Assert.Equal([Init, WslConf], EngineRestartRule.ChangedSinceStart(Incoming, null));

    [Fact]
    public void The_restart_says_why_and_what_happens_to_containers()
    {
        Assert.Equal("The Linux engine restarts to load Dockyard's new start script; containers come back per their restart policy",
            EngineRestartRule.EngineReason([Init]));
        Assert.Equal("The Linux engine restarts to load Dockyard's new start script and Dockyard's new WSL settings; containers come back per their restart policy",
            EngineRestartRule.EngineReason([Init, WslConf]));
    }

    [Theory]
    [InlineData("VERSION=1.0.0\n", "VERSION=1.1.0\n", true, "Engine")]
    [InlineData("VERSION=1.0.0\n", "VERSION=1.1.0\n", false, "None")]
    [InlineData("VERSION=1.1.0\n", "VERSION=1.1.0\n", true, "None")]
    [InlineData(null, "VERSION=1.1.0\n", true, "None")]
    public void The_mac_vm_restarts_for_a_new_root_image_only_while_it_runs(string? installed, string? bundled, bool runs, string expected) =>
        Assert.Equal(Enum.Parse<GuestRestart>(expected), EngineRestartRule.ForImage(installed, bundled, runs));
}
