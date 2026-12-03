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
}
