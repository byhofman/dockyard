using Dockyard.Core;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Hosts.Windows")]
public sealed class WslConfigTests
{
    [Fact]
    public void Creates_the_section_when_there_is_no_file()
    {
        Assert.Equal($"[wsl2]\n{WslConfig.MirroredLine}\n", WslConfig.WithMirroredNetworking(null));
    }

    [Fact]
    public void Adds_to_an_existing_section_and_keeps_the_rest()
    {
        var updated = WslConfig.WithMirroredNetworking("[wsl2]\nmemory=8GB\n");
        Assert.Equal($"[wsl2]\n{WslConfig.MirroredLine}\nmemory=8GB\n", updated);
    }

    [Fact]
    public void Adds_a_section_after_other_ones()
    {
        var updated = WslConfig.WithMirroredNetworking("[experimental]\nsparseVhd=true");
        Assert.Equal($"[experimental]\nsparseVhd=true\n[wsl2]\n{WslConfig.MirroredLine}\n", updated);
    }

    [Theory]
    [InlineData("[wsl2]\nnetworkingMode=nat\n")]
    [InlineData("[wsl2]\n networkingMode = mirrored\n")]
    public void Leaves_a_choice_the_user_made_alone(string existing)
    {
        Assert.Null(WslConfig.WithMirroredNetworking(existing));
    }

    [Fact]
    public void A_commented_out_setting_is_no_choice()
    {
        Assert.NotNull(WslConfig.WithMirroredNetworking("[wsl2]\n# networkingMode=nat\n"));
    }

    [Fact]
    public void Uninstall_takes_back_only_its_own_line()
    {
        var updated = WslConfig.WithMirroredNetworking("[wsl2]\nmemory=8GB\n");
        Assert.Equal("[wsl2]\nmemory=8GB\n", WslConfig.WithoutDockyardLine(updated));
        Assert.Null(WslConfig.WithoutDockyardLine("[wsl2]\nnetworkingMode=mirrored\n"));
    }
}
