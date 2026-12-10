using Dockyard.Core;
using Dockyard.Hosts;
using Xunit;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Hosts.Mac")]
public class MacHostAgentTests
{
    [Fact]
    public void Launchd_runs_the_helper_and_restarts_it_only_after_a_failure()
    {
        var plist = Squeeze(MacLaunchd.HostAgentPlist("/Applications/Dockyard.app/Contents/MacOS/dockyard-host", "/Users/a/.dockyard/vm.json", atLogin: true));

        Assert.Contains("<string>com.byhofman.dockyard.host</string>", plist);
        Assert.Contains("<string>/Applications/Dockyard.app/Contents/MacOS/dockyard-host</string><string>run</string>", plist);
        Assert.Contains("<key>RunAtLoad</key><true/>", plist);
        Assert.Contains("<key>SuccessfulExit</key><false/>", plist);
        Assert.Contains("<key>RunAtLoad</key><false/>", Squeeze(MacLaunchd.HostAgentPlist("/h", "/c", atLogin: false)));
    }

    static string Squeeze(string xml) => string.Concat(xml.Split('\n').Select(l => l.Trim()));

    [Fact]
    public void A_changed_definition_is_loaded_again_before_the_start()
    {
        Assert.StartsWith("launchctl bootout gui/$(id -u)/com.byhofman.dockyard.host", MacLaunchd.StartHost(changed: true));
        Assert.StartsWith("launchctl bootstrap gui/$(id -u) '", MacLaunchd.StartHost(changed: false));
        Assert.EndsWith("launchctl kickstart gui/$(id -u)/com.byhofman.dockyard.host", MacLaunchd.StartHost(changed: false));
    }

    // #465: a bootstrap while the booted-out job still stops its VM fails, and nothing started the engine again.
    [Fact]
    public void A_job_booted_out_is_gone_before_it_is_loaded_again()
    {
        var script = MacLaunchd.StartHost(changed: true);
        var wait = script.IndexOf("while launchctl print gui/$(id -u)/com.byhofman.dockyard.host", StringComparison.Ordinal);
        Assert.InRange(wait, script.IndexOf("launchctl bootout", StringComparison.Ordinal) + 1, script.IndexOf("launchctl bootstrap", StringComparison.Ordinal) - 1);
        Assert.DoesNotContain("while", MacLaunchd.StartHost(changed: false));
    }

    [Theory]
    [InlineData("unhealthy The Linux engine has not answered since 09:00", RecoveryState.Unhealthy)]
    [InlineData("starting The Linux engine stopped without being asked", RecoveryState.Starting)]
    [InlineData("restarted The Linux engine stopped without being asked at 22:34", RecoveryState.Restarted)]
    [InlineData("gave-up The Linux engine stays stopped", RecoveryState.GaveUp)]
    public void The_helpers_recovery_line_reads_as_the_same_recovery_the_windows_host_reports(string line, RecoveryState state)
    {
        var recovery = EngineRecovery.Parse(line);
        Assert.Equal(state, recovery?.State);
        Assert.Equal(line, recovery!.Wire());
    }

    [Fact]
    public void No_recovery_is_none() => Assert.Null(EngineRecovery.Parse(Dockyard.Engine.VmControl.NoRecovery));
}
