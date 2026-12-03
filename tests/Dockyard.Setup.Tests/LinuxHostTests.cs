using Dockyard.Hosts;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Hosts.Linux")]
public sealed class LinuxHostTests
{
    [Fact]
    public void Dockyard_is_installed_when_setup_finished_and_either_app_is_there()
    {
        Assert.True(LinuxLayout.IsInstalled(new HashSet<string>([LinuxLayout.InstalledMarker, PackagedCli]).Contains));
        Assert.True(LinuxLayout.IsInstalled(new HashSet<string>([LinuxLayout.PolkitRule, PackagedDashboard]).Contains));
        Assert.False(LinuxLayout.IsInstalled(new HashSet<string>([LinuxLayout.InstalledMarker]).Contains));
        Assert.False(LinuxLayout.IsInstalled(new HashSet<string>([PackagedCli, PackagedDashboard]).Contains));
    }

    static readonly string PackagedCli = Path.Combine(LinuxLayout.PackageDir, LinuxLayout.Cli);
    static readonly string PackagedDashboard = Path.Combine(LinuxLayout.DashboardPackageDir, LinuxLayout.DashboardName);
    static string Tray(string dir) => Path.Combine(dir, LinuxLayout.TrayName);

    [Fact]
    public void A_CLI_only_install_stands_alone_and_carries_no_tray()
    {
        var files = new HashSet<string>([LinuxLayout.InstalledMarker, PackagedCli]);
        Assert.True(LinuxLayout.IsInstalled(files.Contains));
        Assert.Equal(LinuxLayout.PackageDir, LinuxLayout.CliDirWhere(files.Contains));
        Assert.DoesNotContain(Path.Combine(LinuxLayout.DashboardDirWhere(files.Contains), LinuxLayout.DashboardName), files);
        Assert.Equal(LinuxLayout.TrayHomeDir, LinuxLayout.TrayDirWhere(files.Contains));
    }

    [Fact]
    public void The_tray_is_one_copy_in_its_own_folder_whichever_apps_are_there()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix paths");
        var all = new HashSet<string>([LinuxLayout.InstalledMarker, PackagedCli, PackagedDashboard, Tray(LinuxLayout.TrayPackageDir)]);
        Assert.Equal(LinuxLayout.TrayPackageDir, LinuxLayout.TrayDirWhere(all.Contains));
        Assert.Equal(LinuxLayout.TrayPackageDir, LinuxLayout.TrayDirWhere(all.Where(f => f != PackagedDashboard).ToHashSet().Contains));
        Assert.Equal(LinuxLayout.TrayPackageDir, LinuxLayout.TrayDirWhere(all.Where(f => f != PackagedCli).ToHashSet().Contains));
        Assert.Contains($"Exec=\"{Tray(LinuxLayout.TrayPackageDir)}\"", DesktopEntry.Autostart(Tray(LinuxLayout.TrayDirWhere(all.Contains))));
        Assert.NotEqual(LinuxLayout.PackageDir, LinuxLayout.TrayPackageDir);
        Assert.NotEqual(LinuxLayout.DashboardPackageDir, LinuxLayout.TrayPackageDir);
    }

    [Fact]
    public void A_tray_left_in_an_apps_folder_from_before_is_not_the_tray()
    {
        var files = new HashSet<string>([LinuxLayout.InstalledMarker, PackagedCli, Tray(LinuxLayout.PackageDir), Tray(LinuxLayout.DashboardPackageDir)]);
        Assert.Equal(LinuxLayout.TrayHomeDir, LinuxLayout.TrayDirWhere(files.Contains));
    }

    [Theory]
    [InlineData("/usr/lib/dockyard/dockyard-tray", true)]
    [InlineData("/usr/lib/dockyard-dashboard/dockyard-tray", true)]
    [InlineData("/usr/lib/dockyard/dockyard-tray --background", true)]
    [InlineData("/usr/lib/dockyard/dockyard-tray2", false)]
    [InlineData("/usr/lib/dockyard-tray/dockyard-tray", false)]
    [InlineData("/usr/lib/dockyard/dockyard-cli", false)]
    public void Setup_stops_a_tray_still_running_from_an_apps_folder(string commandLine, bool stops)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix paths");
        Assert.Equal(stops, System.Text.RegularExpressions.Regex.IsMatch(commandLine, LinuxLayout.EmbeddedTrays));
        Assert.Matches(LinuxLayout.EmbeddedTrays, Tray(LinuxLayout.HomeDir));
        Assert.Matches(LinuxLayout.EmbeddedTrays, Tray(LinuxLayout.DashboardHomeDir));
        Assert.DoesNotMatch(LinuxLayout.EmbeddedTrays, Tray(LinuxLayout.TrayHomeDir));
    }

    [Fact]
    public void A_tarball_update_leaves_nothing_the_new_tarball_does_not_have()
    {
        string[] installed = ["/h/dockyard/dockyard-cli", "/h/dockyard/dockyard-tray", "/h/dockyard/libSkiaSharp.so", "/h/dockyard/version"];
        string[] incoming = ["/tmp/x/Dockyard/dockyard-cli"];
        Assert.Equal(["/h/dockyard/dockyard-tray", "/h/dockyard/libSkiaSharp.so"], LinuxLayout.FilesNotIn(installed, incoming));
    }

    [Fact]
    public void Without_apt_or_dnf_each_app_lives_in_the_home_folder_with_its_own_version_file()
    {
        var cli = Path.Combine(LinuxLayout.HomeDir, LinuxLayout.Cli);
        var dashboard = Path.Combine(LinuxLayout.DashboardHomeDir, LinuxLayout.DashboardName);
        var files = new HashSet<string>([LinuxLayout.InstalledMarker, dashboard, Tray(LinuxLayout.TrayHomeDir)]);
        Assert.True(LinuxLayout.IsInstalled(files.Contains));
        Assert.Equal(LinuxLayout.DashboardHomeDir, LinuxLayout.DashboardDirWhere(files.Contains));
        Assert.Equal(Path.Combine(LinuxLayout.DashboardHomeDir, "version"), LinuxLayout.VersionFileIn(LinuxLayout.DashboardDirWhere(files.Contains)));
        Assert.Equal(LinuxLayout.TrayHomeDir, LinuxLayout.TrayDirWhere(files.Contains));
        Assert.Equal(Path.Combine(LinuxLayout.TrayHomeDir, "version"), LinuxLayout.VersionFileIn(LinuxLayout.TrayDirWhere(files.Contains)));

        files = [LinuxLayout.InstalledMarker, cli];
        Assert.True(LinuxLayout.IsInstalled(files.Contains));
        Assert.Equal(Path.Combine(LinuxLayout.HomeDir, "version"), LinuxLayout.VersionFileIn(LinuxLayout.CliDirWhere(files.Contains)));
    }

    [Fact]
    public void A_stray_file_in_the_packaged_folder_does_not_hide_the_app_in_the_home_folder()
    {
        var cli = Path.Combine(LinuxLayout.HomeDir, LinuxLayout.Cli);
        var files = new HashSet<string>([LinuxLayout.InstalledMarker, Tray(LinuxLayout.PackageDir), cli]);
        Assert.Equal(LinuxLayout.HomeDir, LinuxLayout.CliDirWhere(files.Contains));
        Assert.True(LinuxLayout.IsInstalled(files.Contains));
        Assert.Equal(LinuxLayout.PackageDir, LinuxLayout.CliDirWhere(new HashSet<string>([PackagedCli, cli]).Contains));
    }

    [Theory]
    // running, runs from its install, cli wanted, cli there, dashboard wanted, dashboard there → place cli, place dashboard, remove cli, remove dashboard
    [InlineData("Cli", false, true, false, false, false, true, false, false, false)]
    [InlineData("Cli", false, true, true, true, true, true, false, false, false)]
    [InlineData("Cli", true, true, true, true, false, false, true, false, false)]
    [InlineData("Dashboard", true, false, false, true, true, false, false, false, false)]
    [InlineData("Dashboard", false, false, false, true, true, false, true, false, false)]
    [InlineData("Dashboard", true, true, false, true, true, true, false, false, false)]
    [InlineData("Dashboard", true, false, true, true, true, false, false, true, false)]
    [InlineData("Cli", true, true, true, false, true, false, false, false, true)]
    public void Setup_puts_in_place_only_the_apps_chosen_and_the_running_one_brings_itself(string running, bool fromInstall,
        bool cli, bool cliThere, bool dashboard, bool dashboardThere, bool placeCli, bool placeDashboard, bool removeCli, bool removeDashboard)
    {
        var change = LinuxLayout.AppsToChange(Enum.Parse<Dockyard.Core.RunningApp>(running), fromInstall, new(cli, cliThere), new(dashboard, dashboardThere), new(true, true));
        Assert.Equal((placeCli, placeDashboard, removeCli, removeDashboard), (change.PlaceCli, change.PlaceDashboard, change.RemoveCli, change.RemoveDashboard));
        Assert.False(change.PlaceTray || change.RemoveTray);
    }

    [Theory]
    // tray wanted, tray there → place, remove
    [InlineData(true, false, true, false)]
    [InlineData(true, true, false, false)]
    [InlineData(false, true, false, true)]
    [InlineData(false, false, false, false)]
    public void The_tray_is_added_and_removed_like_any_app(bool wanted, bool there, bool place, bool remove)
    {
        var change = LinuxLayout.AppsToChange(Dockyard.Core.RunningApp.Cli, runsFromInstall: false, new(true, true), new(true, true), new(wanted, there));
        Assert.Equal((place, remove), (change.PlaceTray, change.RemoveTray));
    }

    [Theory]
    [InlineData("cli")]
    [InlineData("dashboard")]
    [InlineData("tray")]
    public void Uninstall_removes_every_home_folder_the_running_app_s_last(string app)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix paths");
        var (dir, exe) = app switch
        {
            "cli" => (LinuxLayout.HomeDir, LinuxLayout.Cli),
            "dashboard" => (LinuxLayout.DashboardHomeDir, LinuxLayout.DashboardName),
            _ => (LinuxLayout.TrayHomeDir, LinuxLayout.TrayName),
        };
        var order = LinuxLayout.HomeDirsToRemove(Path.Combine(dir, exe));
        Assert.Equal(new[] { LinuxLayout.HomeDir, LinuxLayout.DashboardHomeDir, LinuxLayout.TrayHomeDir }.Order(), order.Order());
        Assert.Equal(dir, order[^1]);
    }

    [Theory]
    [InlineData("Dockyard-1.2.3-linux-x64.tar.gz", true, false, false)]
    [InlineData("dockyard-dashboard-1.2.3-linux-x64.tar.gz", false, true, false)]
    [InlineData("dockyard-tray-1.2.3-linux-x64.tar.gz", false, false, true)]
    [InlineData("dockyard_1.2.3_amd64.deb", false, false, false)]
    public void Each_app_has_a_tarball_of_its_own(string asset, bool cli, bool dashboard, bool tray)
    {
        Assert.Equal(cli, System.Text.RegularExpressions.Regex.IsMatch(asset, LinuxLayout.Tarball));
        Assert.Equal(dashboard, System.Text.RegularExpressions.Regex.IsMatch(asset, LinuxLayout.DashboardTarball));
        Assert.Equal(tray, System.Text.RegularExpressions.Regex.IsMatch(asset, LinuxLayout.TrayTarball));
    }

    [Theory]
    [InlineData("dockyard-tray_1.2.3_amd64.deb", "apt", true)]
    [InlineData("dockyard-tray-1.2.3-1.x86_64.rpm", "dnf", true)]
    [InlineData("dockyard_1.2.3_amd64.deb", "apt", false)]
    [InlineData("dockyard-dashboard_1.2.3_amd64.deb", "apt", false)]
    public void The_tray_has_a_package_of_its_own(string asset, string packageManager, bool tray)
    {
        Assert.Equal(tray, System.Text.RegularExpressions.Regex.IsMatch(asset, LinuxLayout.TrayPackage(packageManager)));
        Assert.False(System.Text.RegularExpressions.Regex.IsMatch(asset, LinuxLayout.AppPackage(packageManager)) && tray);
    }

    [Theory]
    [InlineData("ID=ubuntu\nID_LIKE=debian\nVERSION_CODENAME=noble\nUBUNTU_CODENAME=noble\n", "ubuntu", "apt", "noble")]
    [InlineData("ID=debian\nVERSION_CODENAME=bookworm\n", "debian", "apt", "bookworm")]
    [InlineData("ID=linuxmint\nID_LIKE=\"ubuntu debian\"\nVERSION_CODENAME=wilma\nUBUNTU_CODENAME=noble\n", "linuxmint", "apt", "noble")]
    [InlineData("ID=fedora\nVERSION_ID=41\n", "fedora", "dnf", null)]
    [InlineData("ID=\"rhel\"\nID_LIKE=\"fedora\"\n", "rhel", "dnf", null)]
    [InlineData("ID=arch\n", "arch", null, null)]
    public void Parses_os_release(string text, string id, string? packageManager, string? codename)
    {
        var os = OsRelease.Parse(text);
        Assert.Equal(id, os.Id);
        Assert.Equal(packageManager, os.PackageManager);
        Assert.Equal(codename, os.Codename);
    }

    [Theory]
    [InlineData("dockyard_1.2.3_amd64.deb", true)]
    [InlineData("dockyard-dashboard_1.2.3_amd64.deb", false)]
    [InlineData("dockyard-linux-x64", false)]
    [InlineData("Dockyard-0.3.0-linux-x64.tar.gz", false)]
    public void Update_check_looks_for_the_package_with_the_command(string asset, bool matches) =>
        Assert.Equal(matches, System.Text.RegularExpressions.Regex.IsMatch(asset, LinuxLayout.AppPackage("apt")));

    [Fact]
    public void Autostart_entry_runs_the_tray()
    {
        var entry = DesktopEntry.Autostart("/usr/lib/dockyard/dockyard-tray");
        Assert.Contains("Exec=\"/usr/lib/dockyard/dockyard-tray\"\n", entry);
        Assert.StartsWith("[Desktop Entry]\nType=Application", entry);
    }

    [Fact]
    public void Setup_script_is_embedded_with_the_polkit_rule()
    {
        using var stream = typeof(LinuxHost).Assembly.GetManifestResourceStream("setup-linux.sh");
        Assert.NotNull(stream);
        var script = new StreamReader(stream).ReadToEnd();
        Assert.Contains("org.freedesktop.systemd1.manage-units", script);
        Assert.Contains("subject.isInGroup(\"docker\")", script);
        Assert.Contains("systemctl enable --now docker.socket", script);
    }

    [Fact]
    public void Uninstall_removes_the_CLI_last()
    {
        using var stream = typeof(LinuxHost).Assembly.GetManifestResourceStream("setup-linux.sh");
        var script = new StreamReader(stream!).ReadToEnd();
        var uninstall = script[script.IndexOf("  uninstall)", StringComparison.Ordinal)..];
        var packages = uninstall[uninstall.IndexOf("case \"$family\" in", StringComparison.Ordinal)..];
        Assert.Contains("dockyard-dashboard dockyard", packages);
        Assert.DoesNotContain("rm -", packages);
        Assert.DoesNotContain("systemctl", packages);
        Assert.Contains("rm -rf /usr/local/lib/dockyard", uninstall[..uninstall.IndexOf("case \"$family\" in", StringComparison.Ordinal)]);
    }
}
