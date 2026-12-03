using Dockyard.Core;
using Dockyard.Hosts;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Unit")]
[Trait("Kind", "Integration")]
[Trait("Component", "Hosts.Mac")]
[Trait("Component", "Updates")]
public sealed class MacUpdateTests
{
    [Fact]
    public void Finds_the_enclosing_app_bundle()
    {
        var app = Path.Combine(Path.GetTempPath(), "Applications", "Dockyard.app");
        Assert.Equal(app, MacBundles.Bundle(Path.Combine(app, "Contents", "MacOS") + Path.DirectorySeparatorChar));
        Assert.Null(MacBundles.Bundle(Path.Combine(Path.GetTempPath(), "Downloads", "Dockyard") + Path.DirectorySeparatorChar));
    }

    [Theory]
    [InlineData("Dockyard-1.2.0-macos.zip", true, false, false, false, false)]
    [InlineData("Dockyard-Tray-1.2.0-macos.zip", false, true, false, false, false)]
    [InlineData("Dockyard-1.2.0-macos-engine-only.zip", false, false, false, false, false)]
    [InlineData("dockyard-macos-arm64", false, false, true, false, false)]
    [InlineData("dockyard-host-macos-arm64", false, false, false, true, false)]
    [InlineData("dockyard-vm-1.2.0-aarch64.tar.gz", false, false, false, false, true)]
    public void Each_part_has_an_asset_of_its_own(string asset, bool bundle, bool tray, bool cli, bool host, bool vm)
    {
        Assert.Equal(bundle, System.Text.RegularExpressions.Regex.IsMatch(asset, MacReleases.BundleZip));
        Assert.Equal(tray, System.Text.RegularExpressions.Regex.IsMatch(asset, MacReleases.TrayZip));
        Assert.Equal(cli, System.Text.RegularExpressions.Regex.IsMatch(asset, MacReleases.CliAsset));
        Assert.Equal(host, System.Text.RegularExpressions.Regex.IsMatch(asset, MacReleases.HostAsset));
        Assert.Equal(vm, System.Text.RegularExpressions.Regex.IsMatch(asset, ComponentIndex.VmAsset));
    }

    [Fact]
    public void Swap_script_waits_for_the_tray_then_replaces_and_reopens()
    {
        var script = MacScripts.SwapScript(4242, "/tmp/u/Dockyard.app", "/Users/me/Applications/Dockyard.app", _ => false);
        Assert.Contains("while kill -0 4242", script);
        Assert.Contains("mv '/tmp/u/Dockyard.app' '/Users/me/Applications/Dockyard.app'", script);
        Assert.Contains("open '/Users/me/Applications/Dockyard.app'\n", script);
    }

    [Fact]
    public void Swap_script_stops_the_menu_bar_app_and_the_dashboard_of_the_old_bundle_but_not_the_engine()
    {
        var oldTray = "/Users/me/Applications/Dockyard.app/Contents/MacOS/Dockyard";
        var script = MacScripts.SwapScript(4242, "/tmp/u/Dockyard.app", "/Users/me/Applications/Dockyard.app", path => path == oldTray);
        var stop = script.IndexOf("pkill -f '^/Users/me/Applications/Dockyard\\.app/Contents/MacOS/(Dockyard Dashboard|Dockyard)( |$)'", StringComparison.Ordinal);
        Assert.True(stop > script.IndexOf("while kill -0", StringComparison.Ordinal));
        Assert.True(stop < script.IndexOf("mv ", StringComparison.Ordinal));
        Assert.DoesNotContain("dockyard-host", script);
    }

    [Theory]
    [InlineData("/Users/me/Applications/Dockyard.app/Contents/MacOS/Dockyard Dashboard", true)]
    [InlineData("/Users/me/Applications/Dockyard.app/Contents/MacOS/Dockyard Dashboard --show", true)]
    [InlineData("/Users/me/Applications/Dockyard.app/Contents/MacOS/Dockyard", false)]
    [InlineData("/Users/me/Applications/Dockyard.app/Contents/MacOS/dockyard-host --vm", false)]
    [InlineData("/Users/me/Applications/Dockyard.app/Contents/MacOS/Dockyard Dashboard2", false)]
    [InlineData("/Users/me/Applications/Dockyard.app/Contents/MacOS/DockyardX", false)]
    [InlineData("/Users/me/Applications/DockyardXapp/Contents/MacOS/Dockyard Dashboard", false)]
    [InlineData("/Applications/Dockyard.app/Contents/MacOS/Dockyard Dashboard", false)]
    [InlineData("less /Users/me/Applications/Dockyard.app/Contents/MacOS/Dockyard Dashboard", false)]
    public void A_bundle_stops_its_dashboard_by_its_whole_name(string commandLine, bool stops) =>
        Assert.Equal(stops, System.Text.RegularExpressions.Regex.IsMatch(commandLine, MacBundles.BundleAppsPattern("/Users/me/Applications/Dockyard.app", _ => false)));

    [Theory]
    [InlineData("/Users/me/Applications/Dockyard.app/Contents/MacOS/Dockyard", true)]
    [InlineData("/Users/me/Applications/Dockyard.app/Contents/MacOS/Dockyard Dashboard", true)]
    [InlineData("/Users/me/Applications/Dockyard.app/Contents/MacOS/dockyard-host", false)]
    [InlineData("/Users/me/Applications/Dockyard.app/Contents/MacOS/DockyardX", false)]
    public void A_bundle_from_before_the_tray_had_its_own_stops_that_tray_too(string commandLine, bool stops) =>
        Assert.Equal(stops, System.Text.RegularExpressions.Regex.IsMatch(commandLine,
            MacBundles.BundleAppsPattern("/Users/me/Applications/Dockyard.app", path => path == "/Users/me/Applications/Dockyard.app/Contents/MacOS/Dockyard")));

    [Theory]
    [InlineData("/Applications/Dockyard Tray.app/Contents/MacOS/dockyard-tray", true)]
    [InlineData("/Applications/Dockyard Tray.app/Contents/MacOS/dockyard-tray --hidden", true)]
    [InlineData("/Applications/Dockyard Tray.app/Contents/MacOS/dockyard-tray-helper", false)]
    [InlineData("/Applications/Dockyard Tray.app.old/Contents/MacOS/dockyard-tray", false)]
    public void The_tray_stops_by_its_whole_name(string commandLine, bool stops) =>
        Assert.Equal(stops, System.Text.RegularExpressions.Regex.IsMatch(commandLine, MacBundles.ProcessPattern("/Applications/Dockyard Tray.app/Contents/MacOS/dockyard-tray")));

    // The patterns go to pgrep and pkill, whose regular expressions are POSIX extended ones, not .NET's.
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    [Fact]
    public async Task Pgrep_finds_the_dashboard_and_not_what_sits_next_to_it()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "pgrep is Unix");
        Assert.SkipUnless(File.Exists("/usr/bin/pgrep") || File.Exists("/bin/pgrep"), "No pgrep");
        var bundle = Path.Combine(Directory.CreateTempSubdirectory("dockyard-pgrep").FullName, "Dock(yard).app");
        var macos = Path.Combine(bundle, "Contents", "MacOS");
        Directory.CreateDirectory(macos);
        List<System.Diagnostics.Process> started = [];
        try
        {
            foreach (var name in new[] { MacLayout.DashboardName, "dockyard-host", MacLayout.DashboardName + "2" })
            {
                // A link, not a copy: a file just written cannot be run (ETXTBSY) while a fork elsewhere in this process still holds it open.
                // To the shell, not sleep: a multi-call coreutils (uutils on Ubuntu 26.04) refuses to run under another name.
                File.CreateSymbolicLink(Path.Combine(macos, name), "/bin/sh");
                started.Add(System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(macos, name), ["-c", "read _"]) { RedirectStandardInput = true })!);
            }
            var pgrep = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("pgrep", ["-f", MacBundles.BundleAppsPattern(bundle, File.Exists)]) { RedirectStandardOutput = true })!;
            var found = (await pgrep.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken)).Split('\n', StringSplitOptions.RemoveEmptyEntries);
            await pgrep.WaitForExitAsync(TestContext.Current.CancellationToken);

            Assert.Equal([started[0].Id.ToString()], found);
        }
        finally
        {
            foreach (var process in started) process.Kill();
            Directory.Delete(Path.GetDirectoryName(bundle)!, recursive: true);
        }
    }
}
