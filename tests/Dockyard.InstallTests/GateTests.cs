namespace Dockyard.InstallTests;

[Trait("Kind", "Unit")]
[Trait("Component", "Install.Gate")]
public class GateTests
{
    [Theory]
    [InlineData(InstallOs.Windows, InstallOs.Windows, true, null)]
    [InlineData(InstallOs.Windows, InstallOs.Linux, true, "Runs on Windows only")]
    [InlineData(InstallOs.MacOS | InstallOs.Linux, InstallOs.Linux, true, null)]
    [InlineData(InstallOs.MacOS | InstallOs.Linux, InstallOs.MacOS, true, null)]
    [InlineData(InstallOs.MacOS | InstallOs.Linux, InstallOs.Windows, true, "Runs on MacOS, Linux only")]
    [InlineData(InstallOs.Windows, InstallOs.Windows, false, "set DOCKYARD_INSTALL_TESTS=1")]
    [InlineData(InstallOs.Linux, InstallOs.MacOS, false, "set DOCKYARD_INSTALL_TESTS=1")]
    [InlineData(InstallOs.Linux, InstallOs.None, true, "Runs on Linux only")]
    public void The_skip_decision_follows_the_env_var_and_the_declared_systems(InstallOs declared, InstallOs current, bool enabled, string? reason)
    {
        var skip = Gate.SkipReason(declared, current, enabled);
        if (reason is null) Assert.Null(skip); else Assert.Contains(reason, skip);
    }

    [Fact]
    public void An_install_fact_is_in_the_Install_category_and_skips_here_without_the_env_var()
    {
        var attribute = new InstallFactAttribute(InstallOs.Windows | InstallOs.MacOS | InstallOs.Linux);
        Assert.Contains(new KeyValuePair<string, string>("Category", "Install"), attribute.GetTraits());
        Assert.Equal(Gate.Flag("DOCKYARD_INSTALL_TESTS"), attribute.Skip is null);
    }
}
