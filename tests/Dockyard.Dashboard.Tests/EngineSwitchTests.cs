using Dockyard.Dashboard.Shell;
using Dockyard.Hosts;

namespace Dockyard.Dashboard.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "EngineMenu")]
public sealed class EngineSwitchTests
{
    [Fact]
    public void Each_engine_is_named_and_switches_to_the_other()
    {
        Assert.Equal("Linux", EngineSwitch.Name(EngineId.Linux));
        Assert.Equal("Windows", EngineSwitch.Name(EngineId.Windows));
        Assert.Equal(EngineId.Windows, EngineSwitch.Other(EngineId.Linux));
        Assert.Equal(EngineId.Linux, EngineSwitch.Other(EngineId.Windows));
        Assert.Contains("The Windows engine keeps running", EngineSwitch.Message(EngineId.Linux, stopsOther: false));
    }
}
