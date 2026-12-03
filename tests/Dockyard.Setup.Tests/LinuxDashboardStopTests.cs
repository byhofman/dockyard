using Dockyard.Hosts;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Integration")]
[Trait("Component", "Hosts.Linux")]
public sealed class LinuxDashboardStopTests
{
    [Theory]
    [InlineData("/usr/lib/dockyard-dashboard/dockyard-dashboard", true)]
    [InlineData("/usr/lib/dockyard-dashboard/dockyard-dashboard --section containers", true)]
    [InlineData("/usr/lib/dockyard-dashboard/dockyard-dashboard-helper", false)]
    [InlineData("/opt/other/dockyard-dashboard", false)]
    [InlineData("vim /usr/lib/dockyard-dashboard/dockyard-dashboard", false)]
    public void Setup_stops_the_installed_dashboard_with_or_without_arguments(string commandLine, bool stops) =>
        Assert.Equal(stops, System.Text.RegularExpressions.Regex.IsMatch(commandLine, LinuxLayout.DashboardProcesses));

    [Fact]
    public void A_tarball_dashboard_in_the_home_folder_stops_too() =>
        Assert.Matches(LinuxLayout.DashboardProcesses, LinuxLayout.DashboardHomeDir + "/dockyard-dashboard --section settings");

    // The pattern goes to pgrep, whose regular expressions are POSIX extended ones, not .NET's.
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    [Fact]
    public async Task Pgrep_finds_a_dashboard_started_with_arguments_and_not_what_sits_next_to_it()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "pgrep is Unix");
        Assert.SkipUnless(File.Exists("/usr/bin/pgrep") || File.Exists("/bin/pgrep"), "No pgrep");
        var folder = Path.Combine(Directory.CreateTempSubdirectory("dockyard-pgrep").FullName, "lib (1)");
        Directory.CreateDirectory(folder);
        List<System.Diagnostics.Process> started = [];
        try
        {
            // Links to sh, which takes --section as an argument where sleep would refuse to start. A link, not a copy: a file
            // just written cannot be run (ETXTBSY) while a fork elsewhere in this process still holds it open.
            foreach (var name in new[] { LinuxLayout.DashboardName, LinuxLayout.DashboardName + "2" })
            {
                File.CreateSymbolicLink(Path.Combine(folder, name), "/bin/sh");
            }
            started.Add(System.Diagnostics.Process.Start(Path.Combine(folder, LinuxLayout.DashboardName), ["-c", "sleep 30; :", "--section", "containers"]));
            started.Add(System.Diagnostics.Process.Start(Path.Combine(folder, LinuxLayout.DashboardName + "2"), ["-c", "sleep 30; :"]));
            var pattern = ProcessPatterns.Executable("/usr/lib/dockyard-dashboard/dockyard-dashboard", Path.Combine(folder, LinuxLayout.DashboardName));
            var pgrep = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("pgrep", ["-f", pattern]) { RedirectStandardOutput = true })!;
            var found = (await pgrep.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken)).Split('\n', StringSplitOptions.RemoveEmptyEntries);
            await pgrep.WaitForExitAsync(TestContext.Current.CancellationToken);

            Assert.Equal([started[0].Id.ToString()], found);
        }
        finally
        {
            foreach (var process in started) process.Kill(entireProcessTree: true);
            Directory.Delete(Path.GetDirectoryName(folder)!, recursive: true);
        }
    }
}
