using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Dockyard.Core;
using Dockyard.Hosts;

namespace Dockyard.Setup.Tests;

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

public sealed class InUseFilesTests
{
    [Fact]
    public void A_free_file_goes_and_nothing_stays_behind()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var file = Path.Combine(dir, "docker.exe");
        File.WriteAllText(file, "old");
        InUseFiles.MoveAside(file);
        Assert.Empty(Directory.GetFiles(dir));
    }

    [Fact]
    public void A_file_in_use_moves_aside_so_the_new_one_can_take_its_place()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows locks open files");
        var dir = Directory.CreateTempSubdirectory().FullName;
        var file = Path.Combine(dir, "docker.exe");
        File.WriteAllText(file, "old");
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
        {
            InUseFiles.MoveAside(file);
            File.WriteAllText(file, "new");
        }
        Assert.Equal("new", File.ReadAllText(file));
        InUseFiles.CleanUp(dir);
        Assert.Equal([file], Directory.GetFiles(dir));
    }

    [Fact]
    public void Clean_up_only_takes_what_was_moved_aside()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        Directory.CreateDirectory(Path.Combine(dir, "cli-plugins"));
        File.WriteAllText(Path.Combine(dir, "docker.exe"), "");
        File.WriteAllText(Path.Combine(dir, "cli-plugins", "docker-compose.exe.abc.old"), "");
        InUseFiles.CleanUp(dir);
        Assert.Equal(["docker.exe"], Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Select(Path.GetFileName));
    }
}

public sealed class ChecksumsTests
{
    [Fact]
    public void Verifies_against_sha256sum_output()
    {
        var file = Path.Combine(Directory.CreateTempSubdirectory().FullName, "a.bin");
        File.WriteAllText(file, "content");
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("content")));

        Checksums.Verify($"0000  other\n{hash}  a.bin\n", file);
        Assert.Throws<InvalidOperationException>(() => Checksums.Verify($"{new string('0', 64)}  a.bin\n", file));
        Assert.Throws<InvalidOperationException>(() => Checksums.Verify($"{hash}  other\n", file));
    }
}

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

public sealed class DaemonJsonTests
{
    const string Host = "npipe:////./pipe/docker_windows";

    [Fact]
    public void Names_the_user_so_access_works_without_signing_out()
    {
        Assert.Contains(@"""group"":""docker-users,PC\\ann""", DaemonJson.WithAccessFor(null, Host, @"PC\ann"));
    }

    [Fact]
    public void A_second_run_changes_nothing()
    {
        var once = DaemonJson.WithAccessFor(null, Host, @"PC\ann");
        Assert.Equal(once, DaemonJson.WithAccessFor(once, Host, @"PC\ANN"));
    }

    [Fact]
    public void Keeps_other_users_and_settings()
    {
        var config = DaemonJson.WithAccessFor("""{"group":"docker-users,PC\\bob","debug":true}""", Host, @"PC\ann");
        Assert.Contains(@"docker-users,PC\\bob,PC\\ann", config);
        Assert.Contains(@"""debug"":true", config);
    }

    [Fact]
    public void A_name_that_does_not_resolve_is_left_out()
    {
        Assert.Contains(@"""group"":""docker-users""", DaemonJson.WithAccessFor(null, Host, null));
    }

    [Fact]
    public void A_broken_file_is_reported_and_not_replaced()
    {
        var e = Assert.Throws<InvalidOperationException>(() => DaemonJson.WithAccessFor("""{ "registry-mirrors": ["https://mirror"], }x""", Host, null));
        Assert.Equal($"{DaemonJson.FilePath} is not valid JSON; it was left as it is", e.Message);
    }
}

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
