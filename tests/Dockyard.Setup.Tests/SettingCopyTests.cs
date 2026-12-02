using Dockyard.Core;
using Dockyard.Hosts;

namespace Dockyard.Setup.Tests;

// What front ends show of the catalog and the settings, decided here once.
[Trait("Kind", "Unit")]
[Trait("Component", "Settings")]
public sealed class SettingCopyTests
{
    [Fact]
    public void The_Linux_engine_only_badge_is_shown_on_Windows_only()
    {
        var linuxOnly = SettingDefinitions.For([]).First(d => d.Key == SettingDefinitions.ContainerDomains);
        var everywhere = SettingDefinitions.For([]).First(d => d.Key == SettingDefinitions.StartEngineAtLogon);
        Assert.True(linuxOnly.LinuxEngineOnly);
        Assert.True(SettingDefinitions.ShowsLinuxEngineOnly(linuxOnly, windows: true));
        Assert.False(SettingDefinitions.ShowsLinuxEngineOnly(linuxOnly, windows: false));
        Assert.False(SettingDefinitions.ShowsLinuxEngineOnly(everywhere, windows: true));
        Assert.Equal(OperatingSystem.IsWindows(), SettingDefinitions.ShowsLinuxEngineOnly(linuxOnly));
    }
}
