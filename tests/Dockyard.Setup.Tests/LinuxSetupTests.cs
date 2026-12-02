using Dockyard.Core;
using Dockyard.Hosts;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Hosts.Linux")]
public sealed class LinuxSetupTests
{
    [Theory]
    [InlineData(true, false, false, false, false, false, "")]
    [InlineData(false, true, false, false, true, false, "sudo -n")]
    [InlineData(false, false, true, true, true, true, "pkexec")]
    [InlineData(false, false, false, true, true, true, "sudo")]
    [InlineData(false, false, false, true, false, true, "pkexec")]
    public void Elevation_uses_the_least_interrupting_way(bool root, bool passwordless, bool display, bool pkexec, bool sudo, bool terminal, string expected)
    {
        Assert.Equal(expected, string.Join(' ', LinuxElevation.Prefix(root, passwordless, display, pkexec, sudo, terminal)!));
    }

    [Theory]
    [InlineData(true, true, false, true)]
    [InlineData(true, false, true, true)]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, true, false)]
    public void Sudo_can_ask_on_the_controlling_terminal_when_the_output_goes_to_a_pipe(bool controllingTerminal, bool input, bool error, bool asks)
    {
        Assert.Equal(asks, Terminal.ElevationCanAskWith(controllingTerminal, input, error));
    }

    [Fact]
    public void Silent_without_any_way_to_ask_has_no_way_up()
    {
        Assert.Null(LinuxElevation.Prefix(false, false, false, true, true, false));
    }

    [Theory]
    [InlineData("apt", "dockyard_1.2.3_amd64.deb", "dockyard-dashboard_1.2.3_amd64.deb")]
    [InlineData("dnf", "dockyard-1.2.3-1.x86_64.rpm", "dockyard-dashboard-1.2.3-1.x86_64.rpm")]
    public void Package_patterns_match_the_release_assets_and_not_each_other(string manager, string app, string dashboard)
    {
        Assert.Matches(LinuxLayout.AppPackage(manager), app);
        Assert.DoesNotMatch(LinuxLayout.AppPackage(manager), dashboard);
        Assert.Matches(LinuxLayout.DashboardPackage(manager), dashboard);
        Assert.DoesNotMatch(LinuxLayout.DashboardPackage(manager), app);
    }

    [Theory]
    [InlineData(null, null, false)]
    [InlineData("", "", false)]
    [InlineData(":0", null, true)]
    [InlineData(null, "wayland-0", true)]
    public void Display_detection(string? display, string? wayland, bool expected)
    {
        Assert.Equal(expected, LinuxLayout.HasDisplay(display, wayland));
    }

    [Theory]
    [InlineData("ID=arch\n", false)]
    [InlineData("ID=ubuntu\n", true)]
    [InlineData("ID=fedora\n", true)]
    public void Only_apt_and_dnf_get_packages(string text, bool expected)
    {
        Assert.Equal(expected, OsRelease.Parse(text).HasPackages);
    }
}
