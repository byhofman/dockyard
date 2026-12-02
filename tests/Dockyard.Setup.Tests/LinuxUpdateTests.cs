using Dockyard.Core;
using Dockyard.Hosts;

namespace Dockyard.Setup.Tests;

[System.Runtime.Versioning.SupportedOSPlatform("linux")]
[Trait("Kind", "Unit")]
[Trait("Component", "Hosts.Linux")]
[Trait("Component", "Updates")]
public sealed class LinuxUpdateTests
{
    static readonly Release Cli = new(new Version(2, 0, 0), "cli/2.0.0", null);
    static readonly Release Dashboard = new(new Version(2, 1, 0), "dashboard/2.1.0", null);

    [Fact]
    public void Each_app_updates_from_its_own_release_and_brings_nothing_of_the_other_along()
    {
        Assert.Equal([(Component.Dashboard, "dashboard/2.1.0")], LinuxHost.AppUpdates([(Component.Dashboard, Dashboard), (Component.Kind, null)]));
        Assert.Equal([(Component.DockyardCli, "cli/2.0.0")], LinuxHost.AppUpdates([(Component.DockyardCli, Cli)]));
        Assert.Equal([(Component.Dashboard, "dashboard/2.1.0"), (Component.DockyardCli, "cli/2.0.0")],
            LinuxHost.AppUpdates([(Component.Dashboard, Dashboard), (Component.DockyardCli, Cli)]));
        Assert.Empty(LinuxHost.AppUpdates([(Component.Dashboard, null)]));
    }

    [Fact]
    public void The_tray_updates_from_its_own_release_alone()
    {
        var tray = new Release(new Version(2, 2, 0), "tray/v2.2.0", null);
        Assert.Equal([(Component.Tray, "tray/v2.2.0")], LinuxHost.AppUpdates([(Component.Tray, tray), (Component.Kind, null)]));
        Assert.Empty(LinuxHost.AppUpdates([(Component.Tray, null)]));
    }
}
