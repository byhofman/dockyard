using System.Runtime.Versioning;
using System.Text;
using Dockyard.Core;
using Dockyard.Hosts;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Hosts.Mac")]
public sealed class MacInstallTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("dockyard-mac-tests").FullName;
    string Plugins => Directory.CreateDirectory(Path.Combine(dir, "cli-plugins")).FullName;
    string Links => Path.Combine(dir, "links");

    public void Dispose() => Directory.Delete(dir, recursive: true);

    string OtherAppPlugin(string content = "other app")
    {
        var inOtherApp = Path.Combine(dir, "OtherApp-docker-compose");
        File.WriteAllText(inOtherApp, content);
        var link = Path.Combine(Plugins, "docker-compose");
        File.CreateSymbolicLink(link, inOtherApp);
        return link;
    }

    static MemoryStream Bytes(string text) => new(Encoding.UTF8.GetBytes(text));

    [Fact]
    public async Task A_download_replaces_a_symlink_without_writing_through_it()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Symlinks need a privilege on Windows");
        var link = OtherAppPlugin();

        await Downloads.WriteReplacing(Bytes("dockyard"), link);

        Assert.Equal("other app", File.ReadAllText(Path.Combine(dir, "OtherApp-docker-compose")));
        Assert.Null(new FileInfo(link).LinkTarget);
        Assert.Equal("dockyard", File.ReadAllText(link));
        Assert.False(File.Exists(link + ".download"));
    }

    [Fact]
    public async Task A_failed_download_keeps_the_existing_file()
    {
        var target = Path.Combine(dir, "docker");
        File.WriteAllText(target, "working");

        await Assert.ThrowsAsync<IOException>(() => Downloads.WriteReplacing(new FailingStream(), target));

        Assert.Equal("working", File.ReadAllText(target));
        Assert.False(File.Exists(target + ".download"));
    }

    [Fact]
    public void Another_apps_plugin_link_comes_back_on_uninstall()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Symlinks need a privilege on Windows");
        var link = OtherAppPlugin();

        MacPlugins.SetAsideLinkedPlugin(link, Links);
        Assert.False(File.Exists(link));
        File.WriteAllText(link, "dockyard");

        MacPlugins.RemovePlugin(link, Links);
        Assert.NotNull(new FileInfo(link).LinkTarget);
        Assert.Equal("other app", File.ReadAllText(link));
    }

    [Fact]
    public void A_link_to_an_uninstalled_app_is_set_aside_and_restored_too()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Symlinks need a privilege on Windows");
        var link = OtherAppPlugin();
        File.Delete(Path.Combine(dir, "OtherApp-docker-compose"));

        MacPlugins.SetAsideLinkedPlugin(link, Links);
        Assert.Null(new FileInfo(link).LinkTarget);

        MacPlugins.RemovePlugin(link, Links);
        Assert.NotNull(new FileInfo(link).LinkTarget);
    }

    [Fact]
    public void Removing_a_plugin_twice_leaves_another_apps_link_where_it_is()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Symlinks need a privilege on Windows");
        var link = OtherAppPlugin();
        MacPlugins.SetAsideLinkedPlugin(link, Links);
        File.WriteAllText(link, "dockyard");

        MacPlugins.RemovePlugin(link, Links);
        MacPlugins.RemovePlugin(link, Links);

        Assert.NotNull(new FileInfo(link).LinkTarget);
    }

    [Fact]
    public void Dockyards_own_plugin_is_just_removed()
    {
        var plugin = Path.Combine(Plugins, "docker-buildx");
        File.WriteAllText(plugin, "dockyard");

        MacPlugins.SetAsideLinkedPlugin(plugin, Links);
        Assert.True(File.Exists(plugin));

        MacPlugins.RemovePlugin(plugin, Links);
        Assert.False(File.Exists(plugin));
    }

    [Fact]
    public void Removing_plugins_when_the_folder_is_gone_is_fine() =>
        MacPlugins.RemovePlugin(Path.Combine(dir, "gone", "docker-compose"), Links);

    [Theory]
    [InlineData("orbstack\n", "orbstack")]
    [InlineData(null, "default")]
    [InlineData(" ", "default")]
    public void Uninstall_returns_to_the_context_from_before_the_install(string? saved, string expected) =>
        Assert.Equal(expected, MacSetup.ContextToRestore(saved));

    [Theory]
    [InlineData("/Applications/Dockyard.app/Contents/MacOS/", "/Applications/Dockyard.app")]
    [InlineData("/Users/a/Applications/Dockyard.app/Contents/MacOS/", "/Users/a/Applications/Dockyard.app")]
    [InlineData("/Volumes/Dockyard/Dockyard.app/Contents/MacOS/", "/Users/a/Applications/Dockyard.app")]
    [InlineData("/Volumes/Dockyard 1/Dockyard.app/Contents/MacOS/", "/Users/a/Applications/Dockyard.app")]
    [InlineData("/private/var/folders/x/AppTranslocation/ABC/d/Dockyard.app/Contents/MacOS/", "/Users/a/Applications/Dockyard.app")]
    [InlineData("/Users/a/Library/Caches/Dockyard/installer/Dockyard.app/Contents/MacOS/", "/Users/a/Applications/Dockyard.app")]
    public void Install_location_keeps_an_applications_folder_and_moves_everything_else(string baseDirectory, string expected)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix paths");
        Assert.Equal(expected, MacBundles.InstallLocation(baseDirectory, "/Users/a/Applications"));
    }

    [Theory]
    [InlineData("/Users/a/Downloads/")]
    [InlineData("/private/tmp/build/out/")]
    public void The_bare_command_a_one_liner_downloads_installs_into_applications_and_is_not_the_install(string baseDirectory)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix paths");
        Assert.Equal("/Users/a/Applications/Dockyard.app/Contents/MacOS", MacBundles.AppBaseFor(baseDirectory, "/Users/a/Applications"));
    }

    [Fact]
    public void An_installed_bundle_is_found_by_the_login_item_then_in_applications_then_in_the_users_applications()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix paths");
        var root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            string Make(string folder)
            {
                var bundle = Path.Combine(root, folder, "Dockyard.app");
                Directory.CreateDirectory(Path.Combine(bundle, "Contents"));
                File.WriteAllText(Path.Combine(bundle, "Contents", "Info.plist"), $"<string>{MacLayout.BundleId}</string>");
                return bundle;
            }
            var user = Path.Combine(root, "user");
            var system = Path.Combine(root, "system");
            Assert.Null(MacBundles.ExistingBundle(null, user, system));

            var inUser = Make("user");
            Assert.Equal(inUser, MacBundles.ExistingBundle(null, user, system));

            var inSystem = Make("system");
            Assert.Equal(inSystem, MacBundles.ExistingBundle(null, user, system));
            var loginItem = MacLaunchd.LaunchAgentPlist(Path.Combine(inUser, "Contents", "MacOS", "Dockyard"));
            Assert.Equal(inUser, MacBundles.ExistingBundle(loginItem, user, system));
            Assert.Equal(inSystem, MacBundles.ExistingBundle(MacLaunchd.LaunchAgentPlist("/gone/Dockyard.app/Contents/MacOS/Dockyard"), user, system));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Theory]
    [InlineData("/Users/a/Downloads/", "/Applications/Dockyard.app/Contents/MacOS")]
    [InlineData("/Applications/Dockyard.app/Contents/MacOS/", "/Applications/Dockyard.app/Contents/MacOS")]
    public void The_bare_command_works_on_the_bundle_that_is_already_installed(string baseDirectory, string expected)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix paths");
        Assert.Equal(expected, MacBundles.AppBaseFor(baseDirectory, "/Users/a/Applications", "/Applications/Dockyard.app"));
    }

    [Fact]
    public void The_dashboards_bundle_is_updated_for_the_dashboard_alone_and_only_with_a_release()
    {
        var release = new Release(new Version(2, 0, 0), "dashboard/2.0.0", null);
        var tray = new Release(new Version(2, 1, 0), "tray/v2.1.0", null);
        Assert.Same(release, MacBundles.BundleUpdate([(Component.Tray, tray), (Component.Dashboard, release)]));
        Assert.Null(MacBundles.BundleUpdate([(Component.Compose, null), (Component.Tray, tray)]));
        Assert.Null(MacBundles.BundleUpdate([(Component.Dashboard, null), (Component.DockyardCli, release)]));
        Assert.Null(MacBundles.BundleUpdate([]));
    }

    [Fact]
    public void Bundle_version_comes_from_the_installed_info_plist()
    {
        const string plist = "<key>CFBundleShortVersionString</key>\n  <string>1.2.3</string>";
        Assert.Equal(new Version(1, 2, 3), MacBundles.BundleVersion(plist));
        Assert.Null(MacBundles.BundleVersion("<key>Other</key><string>1.2.3</string>"));
    }

    [Fact]
    public void A_dashboard_bundle_from_before_the_tray_had_its_own_is_one_to_replace()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix paths");
        Assert.True(MacBundles.EmbedsTray(new HashSet<string>([BundleBase + "/Dockyard", BundleBase + "/Dockyard Dashboard"]).Contains, BundleBase));
        Assert.False(MacBundles.EmbedsTray(new HashSet<string>([BundleBase + "/Dockyard Dashboard", BundleBase + "/dockyard-host"]).Contains, BundleBase));
    }

    [Theory]
    [InlineData("/Applications/Dockyard Tray.app/Contents/MacOS/", "/Applications/Dockyard Tray.app")]
    [InlineData("/Applications/Dockyard.app/Contents/MacOS/", "/Users/a/Applications/Dockyard Tray.app")]
    [InlineData("/Users/a/Downloads/", "/Users/a/Applications/Dockyard Tray.app")]
    public void The_tray_has_a_bundle_of_its_own_next_to_the_dashboards(string baseDirectory, string expected)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix paths");
        Assert.Equal(expected, MacBundles.InstallLocation(baseDirectory, "/Users/a/Applications", bundleName: MacLayout.TrayBundleName));
        Assert.Equal("/Users/a/Applications/Dockyard.app/Contents/MacOS", MacBundles.AppBaseFor("/Applications/Dockyard Tray.app/Contents/MacOS/", "/Users/a/Applications"));
    }

    [Fact]
    public void The_tray_bundle_is_found_by_the_login_item_and_never_taken_for_the_dashboards()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix paths");
        var root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            string Make(string folder, string name, string id)
            {
                var bundle = Path.Combine(root, folder, name);
                Directory.CreateDirectory(Path.Combine(bundle, "Contents"));
                File.WriteAllText(Path.Combine(bundle, "Contents", "Info.plist"), $"<string>{id}</string>");
                return bundle;
            }
            var user = Path.Combine(root, "user");
            var system = Path.Combine(root, "system");
            var tray = Make("elsewhere", MacLayout.TrayBundleName, MacLayout.TrayBundleId);
            var loginItem = MacLaunchd.LaunchAgentPlist(Path.Combine(tray, "Contents", "MacOS", MacLayout.TrayExeName));
            Assert.Equal(tray, MacBundles.ExistingTrayBundle(loginItem, user, system));
            Assert.Null(MacBundles.ExistingBundle(loginItem, user, system));

            var dashboard = Make("user", MacLayout.BundleName, MacLayout.BundleId);
            Assert.Equal(dashboard, MacBundles.ExistingBundle(loginItem, user, system));
            Assert.Equal(tray, MacBundles.ExistingTrayBundle(loginItem, user, system));
            Assert.Contains(tray, MacBundles.InstalledBundles(loginItem, user, system));
            Assert.Contains(dashboard, MacBundles.InstalledBundles(loginItem, user, system));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Theory]
    [InlineData(Component.Dashboard)]
    [InlineData(Component.Tray)]
    public void Updating_the_dockyard_command_leaves_the_apps_running(Component app)
    {
        IEngineHost host = new MacHost(new FakeRunner());

        Assert.False(host.SelfUpdateStops(app));
    }

    [Fact]
    [SupportedOSPlatform("macos")]
    public async Task Starting_an_engine_that_already_answers_starts_no_second_helper()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "macOS host");
        var runner = new FakeRunner();

        await new MacHost(runner, ping: () => true).Start(EngineId.Linux);

        Assert.Empty(runner.Commands);
    }

    [Fact]
    public void Uninstall_finds_the_app_wherever_it_was_installed()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix paths");
        string Bundle(string path, string id = MacLayout.BundleId)
        {
            Directory.CreateDirectory(Path.Combine(path, "Contents"));
            File.WriteAllText(Path.Combine(path, "Contents", "Info.plist"), $"<key>CFBundleIdentifier</key><string>{id}</string>");
            return path;
        }
        var user = Path.Combine(dir, "user");
        var system = Path.Combine(dir, "system");
        var elsewhere = Path.Combine(dir, "elsewhere");
        var expected = new[] { Bundle(Path.Combine(user, "Dockyard.app")), Bundle(Path.Combine(user, "Dockyard.app.old")), Bundle(Path.Combine(system, "Dockyard.app")), Bundle(Path.Combine(elsewhere, "Dockyard.app")) };
        Bundle(Path.Combine(dir, "unrelated", "Dockyard.app"));
        Bundle(Path.Combine(system, "Dockyard.app.new"), "com.example.not-ours");

        var found = MacBundles.InstalledBundles(MacLaunchd.LaunchAgentPlist(Path.Combine(elsewhere, "Dockyard.app", "Contents", "MacOS", "Dockyard")), user, system);

        Assert.Equal(expected.Order(), found.Order());
    }

    [Fact]
    [SupportedOSPlatform("macos")]
    public async Task Starting_while_another_start_finishes_waits_for_it_and_starts_no_helper()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "macOS host");
        var runner = new FakeRunner();
        var polls = 0;

        await new MacHost(runner, ping: () => ++polls > 3, helperAnswers: () => true).Start(EngineId.Linux);

        Assert.Empty(runner.Commands);
    }

    [Fact]
    [SupportedOSPlatform("macos")]
    public async Task Starting_while_a_helper_is_stopping_touches_nothing_until_it_has_gone()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "macOS host");
        var runner = new FakeRunner();
        var answers = 3;
        

        // Past the wait, the host goes on to prepare and spawn; the home here has no install, which ends the attempt.
        await Assert.ThrowsAnyAsync<Exception>(() => new MacHost(runner, ping: () => false, helperAnswers: () => answers-- > 0).Start(EngineId.Linux));

        Assert.True(answers <= 0, "the helper was still answering when the start moved on");
        Assert.DoesNotContain(runner.Commands, c => c.Contains(" run "));
    }

    [Theory]
    [InlineData(null, false, "Free")]
    [InlineData("/Users/a/.dockyard/docker.sock", true, "Ours")]
    [InlineData("/Users/a/.dockyard/docker.sock", false, "Ours")]
    [InlineData("/Users/a/.orbstack/run/docker.sock", true, "SomeoneElse")]
    [InlineData("/Users/a/.orbstack/run/docker.sock", false, "SomeoneElse")]
    [InlineData(null, true, "SomeoneElse")]
    public void Another_apps_socket_is_never_ours_to_take_even_while_that_app_is_stopped(string? link, bool exists, string expected) =>
        Assert.Equal(Enum.Parse<MacLaunchd.SocketUse>(expected), MacLaunchd.SystemSocketUse(link, exists, "/Users/a/.dockyard/docker.sock"));

    [Fact]
    public void The_socket_daemon_only_creates_a_link_where_nothing_is()
    {
        var plist = MacLaunchd.SocketDaemonPlist("/Users/a b/.dockyard/docker.sock");
        Assert.Contains("[ -e /var/run/docker.sock ] || [ -L /var/run/docker.sock ] || ln -s '/Users/a b/.dockyard/docker.sock' /var/run/docker.sock", plist);
        Assert.Contains("<key>RunAtLoad</key>", plist);
        Assert.Contains("rm -f /Library/LaunchDaemons/com.byhofman.dockyard.socket.plist", MacLaunchd.RemoveSocketDaemon("/x"));
        Assert.Contains("\"$(readlink /var/run/docker.sock)\" = '/x'", MacLaunchd.RemoveSocketDaemon("/x"));
    }

    [Fact]
    public void The_resolver_entry_names_the_relay_on_a_port_that_needs_no_privileges()
    {
        Assert.Contains("/etc/resolver/dockyard.internal", MacScripts.InstallDomainResolver);
        Assert.Contains("port 15353", MacScripts.InstallDomainResolver.Replace("\\n", " "));
    }

    [Fact]
    public void Container_domains_get_their_loopback_address_at_every_boot_and_lose_it_on_uninstall()
    {
        Assert.Contains("<string>alias</string>", MacLaunchd.LoopbackDaemonPlist);
        Assert.Contains("<string>127.77.0.1</string>", MacLaunchd.LoopbackDaemonPlist);
        Assert.Contains("<key>RunAtLoad</key>", MacLaunchd.LoopbackDaemonPlist);
        Assert.Contains("launchctl bootstrap system /Library/LaunchDaemons/com.byhofman.dockyard.loopback.plist", MacLaunchd.InstallLoopbackDaemon);
        Assert.Contains("ifconfig lo0 -alias 127.77.0.1", MacLaunchd.RemoveLoopbackDaemon);
    }

    sealed class FailingStream : MemoryStream
    {
        public override Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken) =>
            throw new IOException("connection lost");
    }

    [Fact]
    public void Uninstall_removes_the_CLI_last()
    {
        var all = MacScripts.AdministratorUninstall(pathEntry: true, resolver: true, socketDaemon: true, cliLink: true, MacLayout.DockerSocket, loopbackDaemon: true);
        Assert.Equal(5, all.Count);
        Assert.Contains(MacLaunchd.RemoveLoopbackDaemon, all);
        Assert.Equal(MacScripts.RemoveCliLink, all[^1]);
        Assert.Equal([MacScripts.RemovePathsEntry], MacScripts.AdministratorUninstall(pathEntry: true, resolver: false, socketDaemon: false, cliLink: false, MacLayout.DockerSocket));
        Assert.Equal([MacScripts.RemoveCliLink], MacScripts.AdministratorUninstall(pathEntry: false, resolver: false, socketDaemon: false, cliLink: true, MacLayout.DockerSocket));
    }

    const string Bundle = "/Users/me/Applications/Dockyard.app";
    static readonly string BundleBase = Bundle + "/Contents/MacOS";

    [Fact]
    public void A_CLI_only_install_needs_no_bundle_and_runs_the_engine_from_its_own_folder()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix paths");
        Assert.Equal(MacLayout.OwnHelper, MacBundles.HelperWhere(_ => false, BundleBase));
        Assert.Equal(MacLayout.OwnAssets, MacBundles.AssetsWhere(_ => false, BundleBase));
        Assert.StartsWith(MacLayout.DataDir + "/", MacLayout.OwnHelper);
        Assert.StartsWith(MacLayout.DataDir + "/", MacLayout.OwnAssets);
        Assert.StartsWith(MacLayout.DataDir + "/", MacLayout.CliExe);
        Assert.Contains($"<string>{MacLayout.OwnHelper}</string>", MacLaunchd.HostAgentPlist(MacBundles.HelperWhere(_ => false, BundleBase), MacLayout.VmConfig, atLogin: true));
        Assert.True(MacBundles.IsInstalled(new HashSet<string>([MacLayout.VmConfig, MacLayout.Docker, MacLayout.CliExe]).Contains));
    }

    [Fact]
    public void A_dashboard_install_is_the_bundle_and_its_engine_parts_come_first()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix paths");
        var helper = BundleBase + "/dockyard-host";
        var vm = Bundle + "/Contents/Resources/vm";
        Assert.Equal(helper, MacBundles.HelperWhere(new HashSet<string>([helper, MacLayout.OwnHelper]).Contains, BundleBase));
        Assert.Equal(vm, MacBundles.AssetsWhere(new HashSet<string>([vm, MacLayout.OwnAssets]).Contains, BundleBase));
        Assert.True(MacBundles.IsInstalled(new HashSet<string>([MacLayout.VmConfig, MacLayout.Docker, Path.Combine(MacBundles.AppBase, MacLayout.DashboardName)]).Contains));
    }

    [Fact]
    public void Removing_one_app_keeps_the_other_because_neither_lives_inside_the_other()
    {
        Assert.False(MacLayout.CliExe.StartsWith(MacBundles.Bundle(MacBundles.AppBase + "/") + "/", StringComparison.Ordinal));
        var dashboard = Path.Combine(MacBundles.AppBase, MacLayout.DashboardName);
        Assert.True(MacBundles.IsInstalled(new HashSet<string>([MacLayout.VmConfig, MacLayout.Docker, dashboard]).Contains));
        Assert.True(MacBundles.IsInstalled(new HashSet<string>([MacLayout.VmConfig, MacLayout.Docker, MacLayout.CliExe]).Contains));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Uninstall_removes_both_apps_and_the_engine_parts_and_the_running_app_last(bool runsFromBundle)
    {
        string[] bundles = [Bundle, "/Applications/Dockyard.app", "/Users/me/Applications/Dockyard Tray.app"];
        var running = runsFromBundle ? BundleBase + "/Dockyard Dashboard" : MacLayout.CliExe;
        var order = MacBundles.AppFilesToRemove(bundles, running);
        string[] everything = [MacLayout.BinDir, MacLayout.CliDir, MacLayout.OwnHostDir, MacLayout.OwnAssets, .. bundles];
        Assert.Equal(everything.Order(), order.Order());
        Assert.Equal(runsFromBundle ? Bundle : MacLayout.CliDir, order[^1]);
    }

    [Fact]
    public async Task The_administrator_step_runs_before_the_app_is_deleted_and_a_failed_one_leaves_the_app()
    {
        List<string> order = [];
        Func<Action<string>, Task> Step(string name, Exception? fails = null) => _ => { order.Add(name); return fails is null ? Task.CompletedTask : Task.FromException(fails); };
        Func<Action<string>, bool, Task> app = (_, _) => { order.Add("app"); return Task.CompletedTask; };

        await MacSetup.Uninstall(_ => { }, removeData: false, Step("user"), Step("system"), app);
        Assert.Equal(["user", "system", "app"], order);

        order.Clear();
        await Assert.ThrowsAsync<InvalidOperationException>(() => MacSetup.Uninstall(_ => { }, false, Step("user"), Step("system", new InvalidOperationException("declined")), app));
        Assert.Equal(["user", "system"], order);
    }

    [Fact]
    public void The_CLI_is_linked_into_usr_local_bin_and_the_link_is_taken_back_only_when_it_is_ours()
    {
        Assert.Equal("/usr/local/bin/dockyard", MacLayout.CliLink);
        Assert.Contains($"ln -sfn {Shell.ShQuote(MacLayout.CliExe)} /usr/local/bin/dockyard", MacScripts.InstallCliLink(MacLayout.CliExe));
        Assert.Contains("readlink /usr/local/bin/dockyard", MacScripts.RemoveCliLink);
        Assert.Contains("*/.dockyard/cli/dockyard)", MacScripts.RemoveCliLink);
        Assert.Equal("dockyard", Path.GetFileName(MacLayout.CliExe));
        Assert.Equal("dockyard-tray", Path.GetFileName(MacBundles.InstalledExe));
        Assert.DoesNotContain("dockyard", MacScripts.SharedCommands);
    }
}
