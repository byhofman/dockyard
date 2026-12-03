using Dockyard.Hosts;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Architecture")]
[Trait("Component", "Hosts.Mac")]
public sealed class MacLayoutTests
{
    [Fact]
    public void MacLayout_holds_only_paths_and_names()
    {
        const System.Reflection.BindingFlags All = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly;
        var type = typeof(MacLayout);
        Assert.All(type.GetFields(All), f => Assert.True(f.IsLiteral, f.Name));
        Assert.All(type.GetProperties(All), p => Assert.Equal(typeof(string), p.PropertyType));
        Assert.Equal(["PluginDirIn"], type.GetMethods(All).Where(m => !m.IsSpecialName).Select(m => m.Name));
    }
}
