using System.IO.Compression;
using Dockyard.Core;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Unit")]
[Trait("Kind", "Integration")]
[Trait("Component", "Setup")]
public sealed class AppFilesTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory().FullName;

    public void Dispose() => Directory.Delete(dir, recursive: true);

    string Zip(params string[] entries)
    {
        var zip = Path.Combine(Directory.CreateTempSubdirectory().FullName, "d.zip");
        using var archive = ZipFile.Open(zip, ZipArchiveMode.Create);
        foreach (var entry in entries)
        {
            using var writer = new StreamWriter(archive.CreateEntry(entry).Open());
            writer.Write(entry);
        }
        return zip;
    }

    [Fact]
    public void An_app_is_in_place_only_while_every_file_it_brought_is_there()
    {
        Assert.False(AppFiles.AllPresent(dir, AppFiles.TrayManifest));
        AppFiles.Extract(Zip("dockyard-tray.exe", "libSkiaSharp.dll"), dir, AppFiles.TrayManifest);
        Assert.True(AppFiles.AllPresent(dir, AppFiles.TrayManifest));

        File.Delete(Path.Combine(dir, "libSkiaSharp.dll"));
        Assert.False(AppFiles.AllPresent(dir, AppFiles.TrayManifest));
    }

    // The dashboard updates itself from a copy of its own installed exe, which Windows keeps locked while it runs: every file
    // the update replaces, that exe included, moves aside instead of being overwritten.
    [Fact]
    public void The_dashboard_updates_over_its_own_running_exe()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows locks a running exe");
        var exe = Path.Combine(dir, "dockyard-dashboard.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), exe);
        File.WriteAllText(Path.Combine(dir, "libSkiaSharp.dll"), "old");
        using var running = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, ["-n", "30", "127.0.0.1"]) { UseShellExecute = false, RedirectStandardOutput = true })!;
        try
        {
            AppFiles.Extract(Zip("dockyard-dashboard.exe", "libSkiaSharp.dll"), dir, AppFiles.DashboardManifest);

            Assert.Equal("dockyard-dashboard.exe", File.ReadAllText(exe));
            Assert.Equal("libSkiaSharp.dll", File.ReadAllText(Path.Combine(dir, "libSkiaSharp.dll")));
            Assert.False(running.HasExited);
        }
        finally
        {
            running.Kill();
            running.WaitForExit();
            InUseFiles.CleanUp(dir);
        }
    }

    [Fact]
    public void Adding_and_removing_leaves_the_rest_of_the_install_alone()
    {
        File.WriteAllText(Path.Combine(dir, "dockyard-tray.exe"), "tray");
        AppFiles.Extract(Zip("dockyard-dashboard.exe", "libSkiaSharp.dll"), dir, AppFiles.DashboardManifest);
        Assert.True(File.Exists(Path.Combine(dir, "dockyard-dashboard.exe")));
        Assert.True(File.Exists(Path.Combine(dir, "libSkiaSharp.dll")));

        AppFiles.Remove(dir, AppFiles.DashboardManifest, _ => { });
        Assert.Equal(["dockyard-tray.exe"], Directory.GetFiles(dir).Select(Path.GetFileName));

        AppFiles.Extract(Zip("dockyard-dashboard.exe"), dir, AppFiles.DashboardManifest);
        Assert.True(File.Exists(Path.Combine(dir, "dockyard-dashboard.exe")));
    }

    [Fact]
    public void Removing_one_app_keeps_the_libraries_the_other_still_lists()
    {
        AppFiles.Extract(Zip("dockyard-tray.exe", "libSkiaSharp.dll", "libHarfBuzzSharp.dll"), dir, AppFiles.TrayManifest);
        AppFiles.Extract(Zip("dockyard-dashboard.exe", "libSkiaSharp.dll", "libHarfBuzzSharp.dll", "av_libglesv2.dll"), dir, AppFiles.DashboardManifest);

        AppFiles.Remove(dir, AppFiles.DashboardManifest, _ => { });

        Assert.Equal(["dockyard-tray.exe", "libHarfBuzzSharp.dll", "libSkiaSharp.dll", AppFiles.TrayManifest],
            Directory.GetFiles(dir).Select(Path.GetFileName).Order(StringComparer.Ordinal));

        AppFiles.Extract(Zip("dockyard-dashboard.exe", "libSkiaSharp.dll", "libHarfBuzzSharp.dll"), dir, AppFiles.DashboardManifest);
        AppFiles.Remove(dir, AppFiles.TrayManifest, _ => { });

        Assert.Equal(["dashboard.files", "dockyard-dashboard.exe", "libHarfBuzzSharp.dll", "libSkiaSharp.dll"],
            Directory.GetFiles(dir).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void A_library_one_app_no_longer_brings_stays_while_the_other_lists_it()
    {
        AppFiles.Extract(Zip("dockyard-tray.exe", "libSkiaSharp.dll"), dir, AppFiles.TrayManifest);
        AppFiles.Extract(Zip("dockyard-dashboard.exe", "libSkiaSharp.dll"), dir, AppFiles.DashboardManifest);

        AppFiles.Extract(Zip("dockyard-dashboard.exe"), dir, AppFiles.DashboardManifest);

        Assert.True(File.Exists(Path.Combine(dir, "libSkiaSharp.dll")));
    }

    [Fact]
    public void Extracting_stays_inside_the_app_directory()
    {
        var outside = Path.Combine(Path.GetDirectoryName(dir)!, $"{Guid.NewGuid():N}.txt");
        AppFiles.Extract(Zip($"../{Path.GetFileName(outside)}"), dir, AppFiles.DashboardManifest);
        Assert.False(File.Exists(outside));
    }

    [Fact]
    public void A_manifest_cannot_remove_files_outside_the_app_directory()
    {
        var outside = Path.Combine(Path.GetDirectoryName(dir)!, $"{Guid.NewGuid():N}.txt");
        File.WriteAllText(outside, "keep");
        File.WriteAllLines(Path.Combine(dir, AppFiles.DashboardManifest), [$"../{Path.GetFileName(outside)}"]);
        AppFiles.Remove(dir, AppFiles.DashboardManifest, _ => { });
        Assert.True(File.Exists(outside));
        File.Delete(outside);
    }

    [Fact]
    public void A_file_the_new_dashboard_no_longer_brings_goes_and_the_rest_stays()
    {
        File.WriteAllText(Path.Combine(dir, "dockyard-tray.exe"), "tray");
        AppFiles.Extract(Zip("dockyard-dashboard.exe", "libOld.dll", "libSkiaSharp.dll"), dir, AppFiles.DashboardManifest);

        AppFiles.Extract(Zip("dockyard-dashboard.exe", "libSkiaSharp.dll"), dir, AppFiles.DashboardManifest);

        Assert.True(File.Exists(Path.Combine(dir, "dockyard-dashboard.exe")));
        Assert.True(File.Exists(Path.Combine(dir, "libSkiaSharp.dll")));
        Assert.False(File.Exists(Path.Combine(dir, "libOld.dll")));
        Assert.True(File.Exists(Path.Combine(dir, "dockyard-tray.exe")));
    }
}
