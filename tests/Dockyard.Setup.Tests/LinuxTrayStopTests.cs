using Dockyard.Hosts;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Unit")]
[Trait("Kind", "Architecture")]
[Trait("Component", "Hosts.Linux")]
public sealed class LinuxTrayStopTests
{
    [Theory]
    [InlineData("/usr/lib/dockyard-tray/dockyard-tray", true)]
    [InlineData("/usr/lib/dockyard-tray/dockyard-tray --background", true)]
    [InlineData("/usr/lib/dockyard-tray/dockyard-tray-helper", false)]
    [InlineData("/opt/other/dockyard-tray", false)]
    [InlineData("/usr/lib/dockyard/dockyard-tray", false)]
    [InlineData("vim /usr/lib/dockyard-tray/dockyard-tray", false)]
    public void Setup_stops_the_installed_tray_and_nothing_else_of_that_name(string commandLine, bool stops) =>
        Assert.Equal(stops, System.Text.RegularExpressions.Regex.IsMatch(commandLine, LinuxLayout.TrayProcesses));

    [Fact]
    public void A_tarball_tray_in_the_home_folder_stops_too() =>
        Assert.Matches(LinuxLayout.TrayProcesses, LinuxLayout.TrayHomeDir + "/dockyard-tray --background");

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
    public async Task Stopping_the_tray_asks_pgrep_for_the_installed_tray_only()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux host");
        var runner = new FakeRunner().Returns("", exitCode: 1);

        await new LinuxComponents(runner, new LinuxRoot(runner), new HttpClient()).StopTray();

        Assert.Equal([$"pgrep -f {LinuxLayout.TrayProcesses}"], runner.Commands);
    }

    [Fact]
    public void Every_app_is_stopped_by_a_pattern_built_from_its_path()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "Dockyard.slnx"))) root = Path.GetDirectoryName(root)!;
        var byHand = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(f => File.ReadAllText(f).Contains("StopMatching(\"", StringComparison.Ordinal))
            .Select(f => Path.GetRelativePath(root, f));
        Assert.Empty(byHand);
    }
}
