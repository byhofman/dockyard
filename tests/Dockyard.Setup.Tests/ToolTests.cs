using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using Dockyard.Core;
using Dockyard.Hosts;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Tools")]
public sealed class ToolTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("dockyard-tool-tests").FullName;

    public void Dispose() => Directory.Delete(dir, recursive: true);

    sealed class FakePackages(bool available = true, SemVer? installed = null, SemVer? newest = null, bool fails = false, bool chooses = true) : IPackageManager
    {
        public bool CanChoose(CliTool tool) => chooses;
        public SemVer? InstalledVersion = installed;
        public List<string> Calls { get; } = [];
        public string Name => "fake";
        public Task<bool> IsAvailable() => Task.FromResult(available);
        public Task<SemVer?> Installed(CliTool tool) => Task.FromResult(InstalledVersion);
        public Task<SemVer?> Available(CliTool tool) => Task.FromResult(newest);

        public Task Install(Action<string> log, CliTool tool)
        {
            Calls.Add("install " + tool.Command);
            if (fails) throw new InvalidOperationException("blocked by policy");
            InstalledVersion = newest ?? new Version(1, 0, 0);
            return Task.CompletedTask;
        }

        Task IPackageManager.Install(Action<string> log, CliTool tool, SemVer? version)
        {
            if (version is null) return Install(log, tool);
            Calls.Add($"install {tool.Command} {version}");
            if (fails) throw new InvalidOperationException("blocked by policy");
            InstalledVersion = version;
            return Task.CompletedTask;
        }

        public Task Remove(Action<string> log, CliTool tool)
        {
            Calls.Add("remove " + tool.Command);
            InstalledVersion = null;
            return Task.CompletedTask;
        }
    }

    sealed class FakeDockyardSource(SemVer? installed = null, bool chooses = false) : IDockyardSource
    {
        public bool CanChoose(CliTool tool) => chooses;
        public SemVer? InstalledVersion = installed;
        public static readonly Release Pin = new(new Version(0, 33, 0), "v0.33.0", "https://example.com/kind");
        public List<string> Calls { get; } = [];
        public Task<SemVer?> Installed(CliTool tool) => Task.FromResult(InstalledVersion);
        public Release? Pinned(CliTool tool) => Pin;

        public Task Install(Action<string> log, CliTool tool, SemVer? version)
        {
            Calls.Add("install " + tool.Command + (version is null ? "" : $" {version}"));
            InstalledVersion = version ?? Pin.Version;
            return Task.CompletedTask;
        }

        public Task Remove(Action<string> log, CliTool tool)
        {
            Calls.Add("remove " + tool.Command);
            InstalledVersion = null;
            return Task.CompletedTask;
        }
    }

    static readonly List<string> Log = [];

    [Fact]
    public async Task Moving_to_the_Dockyard_source_takes_away_the_package_Dockyard_installed()
    {
        var ledger = new ToolLedger(Path.Combine(dir, "package-tools.json"));
        var packages = new FakePackages(newest: new Version(0, 34, 0));
        var dockyard = new FakeDockyardSource();
        var source = ToolSource.PackageManager;
        var tools = new ToolComponents(packages, dockyard, () => source, ledger);

        await tools.Install(Log.Add, Tools.Kind);
        Assert.True(ledger.Has("Kind"));

        source = ToolSource.Dockyard;
        await tools.Install(Log.Add, Tools.Kind);

        Assert.Equal(["install kind", "remove kind"], packages.Calls);
        Assert.Equal(["install kind"], dockyard.Calls);
        Assert.False(ledger.Has("Kind"));
    }

    [Fact]
    public async Task A_package_the_user_had_before_stays_when_moving_to_the_Dockyard_source()
    {
        var ledger = new ToolLedger(Path.Combine(dir, "package-tools.json"));
        var packages = new FakePackages(installed: new Version(0, 33, 0), newest: new Version(0, 34, 0));
        var dockyard = new FakeDockyardSource();
        var source = ToolSource.PackageManager;
        var tools = new ToolComponents(packages, dockyard, () => source, ledger);

        await tools.Install(Log.Add, Tools.Kind);
        Assert.False(ledger.Has("Kind"));

        source = ToolSource.Dockyard;
        await tools.Install(Log.Add, Tools.Kind);

        Assert.DoesNotContain("remove kind", packages.Calls);
        Assert.Equal(["install kind"], dockyard.Calls);
    }

    [Fact]
    public async Task A_package_manager_that_is_not_there_keeps_its_package_when_Dockyard_falls_back()
    {
        var ledger = new ToolLedger(Path.Combine(dir, "package-tools.json"));
        ledger.Add("Kind");
        var packages = new FakePackages(available: false, installed: new Version(0, 33, 0));
        var dockyard = new FakeDockyardSource();

        await new ToolComponents(packages, dockyard, () => ToolSource.PackageManager, ledger).Install(Log.Add, Tools.Kind);

        Assert.Empty(packages.Calls);
        Assert.True(ledger.Has("Kind"));
    }

    [Fact]
    public async Task The_package_manager_brings_a_tool_and_takes_the_place_of_the_Dockyard_source_s_copy()
    {
        var packages = new FakePackages(newest: new Version(0, 34, 0));
        var dockyard = new FakeDockyardSource(installed: new Version(0, 33, 0));

        Assert.True(await new ToolComponents(packages, dockyard).Ensure(Log.Add, Tools.Kind));

        Assert.Equal(["install kind"], packages.Calls);
        Assert.Equal(["remove kind"], dockyard.Calls);
    }

    [Fact]
    public void A_plugin_without_a_link_is_not_a_lost_link()
    {
        var links = Directory.CreateDirectory(Path.Combine(dir, "Links")).FullName;
        var packages = Directory.CreateDirectory(Path.Combine(dir, "Packages")).FullName;
        var package = Directory.CreateDirectory(Path.Combine(packages, "Docker.DockerCompose_Microsoft.Winget.Source_8wekyb3d8bbwe")).FullName;
        File.WriteAllText(Path.Combine(package, "docker-compose.exe"), "");

        Assert.False(Winget.LinkLost(Tools.Compose, [links], [packages]));
    }

    [Fact]
    public async Task A_tool_held_at_a_version_moves_there_also_from_a_newer_one_and_then_stays()
    {
        var packages = new FakePackages(installed: new Version(1, 5, 0), newest: new Version(1, 6, 0));
        var held = new SemVer(1, 2, 0);
        var tools = new ToolComponents(packages, new FakeDockyardSource(), target: _ => held);

        Assert.Equal(held, (await tools.Latest(Tools.Kind))?.Version);
        Assert.True(await tools.Ensure(Log.Add, Tools.Kind));
        Assert.True(await tools.Ensure(Log.Add, Tools.Kind));

        Assert.Equal(["install kind 1.2.0"], packages.Calls);
    }

    [Fact]
    public async Task An_update_to_a_chosen_version_that_fails_says_so_and_setup_leaves_what_is_there()
    {
        var packages = new FakePackages(installed: new Version(1, 5, 0), fails: true);
        var dockyard = new FakeDockyardSource();
        var tools = new ToolComponents(packages, dockyard, target: _ => new SemVer(1, 2, 0));

        var failed = await Assert.ThrowsAsync<InvalidOperationException>(() => tools.Install(Log.Add, Tools.Kind));
        Assert.Contains("1.2.0 could not be installed: blocked by policy", failed.Message);
        Assert.True(await tools.Ensure(Log.Add, Tools.Kind));
        Assert.Empty(dockyard.Calls);
    }

    [Fact]
    public async Task Dockyard_s_copy_stands_in_for_a_chosen_version_only_when_it_is_that_version()
    {
        var same = new FakeDockyardSource();
        Assert.False(await new ToolComponents(new FakePackages(fails: true), same, target: _ => FakeDockyardSource.Pin.Version).Install(Log.Add, Tools.Kind));
        Assert.Equal(["install kind"], same.Calls);

        var other = new FakeDockyardSource();
        await Assert.ThrowsAsync<InvalidOperationException>(() => new ToolComponents(new FakePackages(fails: true), other, target: _ => new SemVer(1, 2, 0)).Install(Log.Add, Tools.Kind));
        Assert.Empty(other.Calls);
    }

    [Fact]
    public async Task Without_its_package_manager_a_chosen_version_fails_an_update_and_setup_puts_a_copy_there_that_still_offers_it()
    {
        var dockyard = new FakeDockyardSource();
        var tools = new ToolComponents(new FakePackages(available: false), dockyard, target: _ => new SemVer(1, 2, 0));

        await Assert.ThrowsAsync<InvalidOperationException>(() => tools.Install(Log.Add, Tools.Kind));
        Assert.Empty(dockyard.Calls);

        Assert.False(await tools.Ensure(Log.Add, Tools.Kind));
        Assert.Equal(["install kind"], dockyard.Calls);
        Assert.Equal(new SemVer(1, 2, 0), (await tools.Latest(Tools.Kind))!.Version);
    }

    // Homebrew has only its newest, so an older version is Dockyard's own download for that one tool.
    [Fact]
    public async Task A_chosen_version_the_package_manager_cannot_bring_comes_from_Dockyard_until_the_newest_is_followed_again()
    {
        var ledger = new ToolLedger(Path.Combine(dir, "package-tools.json"));
        var packages = new FakePackages(newest: new Version(1, 5, 0), chooses: false);
        var dockyard = new FakeDockyardSource(chooses: true);
        SemVer? held = null;
        var tools = new ToolComponents(packages, dockyard, ledger: ledger, target: _ => held);
        await tools.Install(Log.Add, Tools.Kind);

        held = new SemVer(1, 2, 0);
        Assert.Equal((new SemVer(1, 5, 0), "fake"), (await tools.Installed(Tools.Kind), await tools.Source(Tools.Kind)));
        Assert.Equal(held, (await tools.Latest(Tools.Kind))!.Version);
        Assert.False(await tools.Install(Log.Add, Tools.Kind));
        Assert.Equal(["install kind", "remove kind"], packages.Calls);
        Assert.Equal(["install kind 1.2.0"], dockyard.Calls);
        Assert.Equal((held, "Dockyard"), (await tools.Installed(Tools.Kind), await tools.Source(Tools.Kind)));
        await tools.Ensure(Log.Add, Tools.Kind);
        Assert.Single(dockyard.Calls);

        held = null;
        Assert.True(await tools.Install(Log.Add, Tools.Kind));
        Assert.Equal("remove kind", dockyard.Calls[^1]);
        Assert.Equal("fake", await tools.Source(Tools.Kind));
    }

    [Fact]
    public async Task With_the_source_Dockyard_a_chosen_version_is_Dockyard_s_own_download()
    {
        var packages = new FakePackages();
        var dockyard = new FakeDockyardSource(installed: FakeDockyardSource.Pin.Version, chooses: true);
        var tools = new ToolComponents(packages, dockyard, () => ToolSource.Dockyard, target: _ => new SemVer(0, 31, 0));

        await tools.Ensure(Log.Add, Tools.Kind);
        await tools.Ensure(Log.Add, Tools.Kind);

        Assert.Equal(["install kind 0.31.0"], dockyard.Calls);
        Assert.Empty(packages.Calls);
    }

    [Fact]
    public void Chosen_versions_reach_the_administrator_step_as_an_argument_and_nothing_else_passes_for_one()
    {
        Dictionary<Component, SemVer> versions = new() { [Component.Kind] = new(0, 32, 0), [Component.Tray] = new(0, 16, 0, "beta.1") };
        var arguments = TargetVersions.Arguments(versions);

        Assert.Equal(["--versions", "Kind=0.32.0,Tray=0.16.0-beta.1"], arguments);
        Assert.Equal(versions, TargetVersions.Parse(arguments[1]));
        Assert.Empty(TargetVersions.Arguments(new Dictionary<Component, SemVer>()));
        Assert.Empty(TargetVersions.Parse(null));
        foreach (var wrong in new[] { "Kind", "Kind=", "Kind=1.2", "Kind=1.2.3 --force", "Nothing=1.2.3", "Kind=v1.2.3" })
            Assert.Throws<ArgumentException>(() => TargetVersions.Parse(wrong));
    }

    [Fact]
    public async Task A_package_manager_that_cannot_choose_a_version_refuses_one()
    {
        var packages = new FakePackages(installed: new Version(1, 5, 0));
        await Assert.ThrowsAsync<InvalidOperationException>(() => ((IPackageManager)new Plain()).Install(Log.Add, Tools.Kind, new SemVer(1, 2, 0)));
    }

    sealed class Plain : IPackageManager
    {
        public string Name => "plain";
        public Task<bool> IsAvailable() => Task.FromResult(true);
        public Task<SemVer?> Installed(CliTool tool) => Task.FromResult<SemVer?>(null);
        public Task<SemVer?> Available(CliTool tool) => Task.FromResult<SemVer?>(null);
        public Task Install(Action<string> log, CliTool tool) => Task.CompletedTask;
        public Task Remove(Action<string> log, CliTool tool) => Task.CompletedTask;
    }

    [Fact]
    public async Task A_rerun_leaves_a_package_alone_when_there_is_nothing_newer()
    {
        var packages = new FakePackages(installed: new Version(1, 37, 2), newest: new Version(1, 37, 2));

        Assert.True(await new ToolComponents(packages, new FakeDockyardSource()).Ensure(Log.Add, Tools.Kubectl));

        Assert.Empty(packages.Calls);
    }

    [Fact]
    public async Task A_package_manager_that_fails_leaves_the_tool_to_Dockyard_s_copy()
    {
        var dockyard = new FakeDockyardSource();
        List<string> log = [];

        Assert.False(await new ToolComponents(new FakePackages(fails: true), dockyard).Install(log.Add, Tools.Helm));

        Assert.Equal(["install helm"], dockyard.Calls);
        Assert.Contains(log, l => l.Contains("blocked by policy") && l.Contains("Dockyard's copy"));
    }

    [Fact]
    public async Task An_upgrade_that_fails_keeps_the_package_and_brings_back_no_copy_of_Dockyard_s()
    {
        var dockyard = new FakeDockyardSource();
        List<string> log = [];

        Assert.True(await new ToolComponents(new FakePackages(installed: new Version(0, 33, 0), newest: new Version(0, 34, 0), fails: true), dockyard).Ensure(log.Add, Tools.Kind));

        Assert.Empty(dockyard.Calls);
        Assert.Contains(log, l => l.Contains("installed version stays"));
    }

    [Fact]
    public async Task Without_a_package_manager_Dockyard_s_copy_only_changes_with_its_pin()
    {
        var dockyard = new FakeDockyardSource(installed: FakeDockyardSource.Pin.Version);
        var tools = new ToolComponents(new FakePackages(available: false), dockyard);

        await tools.Ensure(Log.Add, Tools.Kind);
        Assert.Empty(dockyard.Calls);

        dockyard.InstalledVersion = new Version(0, 31, 0);
        await tools.Ensure(Log.Add, Tools.Kind);
        Assert.Equal(["install kind"], dockyard.Calls);
    }

    [Fact]
    public async Task Choosing_the_Dockyard_source_keeps_Dockyard_s_copies_and_leaves_the_packages_alone()
    {
        var packages = new FakePackages(installed: new Version(1, 37, 2), newest: new Version(1, 38, 0));
        var dockyard = new FakeDockyardSource();
        var tools = new ToolComponents(packages, dockyard, source: () => ToolSource.Dockyard);

        Assert.Null(tools.Packages);
        Assert.False(await tools.IsManaged(Tools.Kubectl));
        Assert.False(await tools.Install(Log.Add, Tools.Kubectl));
        await tools.Remove(Log.Add, Tools.Kubectl);

        Assert.Empty(packages.Calls);
        Assert.Equal(["install kubectl", "remove kubectl"], dockyard.Calls);
        Assert.Equal(FakeDockyardSource.Pin, await tools.Latest(Tools.Kubectl));
    }

    [Fact]
    public async Task A_tool_left_out_loses_only_Dockyard_s_own_copy_since_the_package_may_be_the_user_s()
    {
        var packages = new FakePackages(installed: new Version(1, 37, 2));
        var dockyard = new FakeDockyardSource(installed: FakeDockyardSource.Pin.Version);

        await new ToolComponents(packages, dockyard).RemoveDockyardCopy(Log.Add, Tools.Kubectl);

        Assert.Empty(packages.Calls);
        Assert.Equal(["remove kubectl"], dockyard.Calls);
    }

    [Fact]
    public async Task Removing_a_tool_takes_away_whichever_copies_there_are()
    {
        var packages = new FakePackages(installed: new Version(1, 37, 2));
        var dockyard = new FakeDockyardSource(installed: FakeDockyardSource.Pin.Version);

        await new ToolComponents(packages, dockyard).Remove(Log.Add, Tools.Kubectl);

        Assert.Equal(["remove kubectl"], packages.Calls);
        Assert.Equal(["remove kubectl"], dockyard.Calls);
    }

    [Fact]
    public async Task A_tool_says_whether_the_package_manager_or_Dockyard_put_it_there()
    {
        Assert.Equal("fake", await new ToolComponents(new FakePackages(installed: new Version(1, 0, 0)), new FakeDockyardSource()).Source(Tools.Kind));
        Assert.Equal("Dockyard", await new ToolComponents(new FakePackages(), new FakeDockyardSource(installed: FakeDockyardSource.Pin.Version)).Source(Tools.Kind));
        Assert.Equal("Dockyard", await new ToolComponents(new FakePackages(installed: new Version(1, 0, 0)), new FakeDockyardSource(installed: FakeDockyardSource.Pin.Version), () => ToolSource.Dockyard).Source(Tools.Kind));
        Assert.Null(await new ToolComponents(new FakePackages(), new FakeDockyardSource()).Source(Tools.Kind));
    }

    [Fact]
    public async Task A_managed_tool_s_latest_is_what_the_package_manager_offers()
    {
        var tools = new ToolComponents(new FakePackages(installed: new Version(4, 3, 2), newest: new Version(4, 4, 0)), new FakeDockyardSource());

        Assert.Equal(new Version(4, 4, 0), (await tools.Latest(Tools.Helm))!.Version);
        Assert.Equal(new Version(4, 3, 2), await tools.Installed(Tools.Helm));
    }

    [Theory]
    [InlineData("Name           Id                 Version Source\n------------------------------------------------\nKubernetes CLI Kubernetes.kubectl 1.37.2  winget\n")]
    [InlineData("Naam           Id                 Versie  Bron\n------------------------------------------------\nKubernetes CLI Kubernetes.kubectl 1.37.2  winget\n")]
    [InlineData("   - \r   \\ \rKubernetes CLI Kubernetes.kubectl 1.37.2 winget")]
    public void Winget_s_version_is_read_from_the_package_row_in_any_language(string output) =>
        Assert.Equal(new Version(1, 37, 2), Winget.VersionAfterId(output, "Kubernetes.kubectl"));

    [Fact]
    public void Winget_s_command_is_its_link_or_else_the_file_in_its_package_folder()
    {
        var links = Directory.CreateDirectory(Path.Combine(dir, "Links")).FullName;
        var packages = Directory.CreateDirectory(Path.Combine(dir, "Packages")).FullName;
        var package = Directory.CreateDirectory(Path.Combine(packages, "Helm.Helm_Microsoft.Winget.Source_8wekyb3d8bbwe", "windows-amd64")).FullName;
        Directory.CreateDirectory(Path.Combine(packages, "Other.Helm_Microsoft.Winget.Source_8wekyb3d8bbwe"));
        File.WriteAllText(Path.Combine(packages, "Other.Helm_Microsoft.Winget.Source_8wekyb3d8bbwe", "helm.exe"), "");

        Assert.Null(Winget.Command(Tools.Helm, [links], [packages]));

        File.WriteAllText(Path.Combine(package, "helm.exe"), "");
        Assert.Equal(Path.Combine(package, "helm.exe"), Winget.Command(Tools.Helm, [links], [packages]));

        File.WriteAllText(Path.Combine(links, "helm.exe"), "");
        Assert.Equal(Path.Combine(links, "helm.exe"), Winget.Command(Tools.Helm, [links], [packages]));
    }

    [Fact]
    public void Winget_s_package_without_its_link_after_a_failed_upgrade_is_not_installed()
    {
        var links = Directory.CreateDirectory(Path.Combine(dir, "Links")).FullName;
        var packages = Directory.CreateDirectory(Path.Combine(dir, "Packages")).FullName;
        var package = Directory.CreateDirectory(Path.Combine(packages, "Helm.Helm_Microsoft.Winget.Source_8wekyb3d8bbwe")).FullName;

        Assert.False(Winget.LinkLost(Tools.Helm, [links], [packages]));
        File.WriteAllText(Path.Combine(package, "helm.exe"), "");
        Assert.True(Winget.LinkLost(Tools.Helm, [links], [packages]));
        File.WriteAllText(Path.Combine(links, "helm.exe"), "");
        Assert.False(Winget.LinkLost(Tools.Helm, [links], [packages]));
    }

    [Fact]
    public void Winget_without_the_package_has_no_version() =>
        Assert.Null(Winget.VersionAfterId("No package found matching input criteria.", "Kubernetes.kubectl"));

    [Fact]
    public void Homebrew_s_version_is_its_stable_one()
    {
        var json = """{"formulae":[{"name":"kind","versions":{"stable":"0.33.0","head":"HEAD","bottle":true}}],"casks":[]}""";
        Assert.Equal(new Version(0, 33, 0), Homebrew.StableVersion(json));
        Assert.Null(Homebrew.StableVersion("not json"));
    }

    [Fact]
    public void Apt_s_version_is_its_candidate()
    {
        var policy = "kubectl:\n  Installed: 1.37.1-1.1\n  Candidate: 1.37.2-1.1\n  Version table:\n";
#pragma warning disable CA1416 // A parser, plain text on any system.
        Assert.Equal(new Version(1, 37, 2), LinuxPackages.CandidateVersion(policy));
        Assert.Null(LinuxPackages.CandidateVersion("N: Unable to locate package kubectl"));
#pragma warning restore CA1416
    }

    [Fact]
    public void One_file_comes_out_of_a_zip()
    {
        var archive = Path.Combine(dir, "helm.archive");
        using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
        {
            using (var w = new StreamWriter(zip.CreateEntry("windows-amd64/helm.exe").Open())) w.Write("helm");
            using (var w = new StreamWriter(zip.CreateEntry("windows-amd64/LICENSE").Open())) w.Write("license");
        }
        var target = Path.Combine(dir, "helm.exe");

        Archives.Extract(archive, "windows-amd64/helm.exe", target);

        Assert.Equal("helm", File.ReadAllText(target));
        Assert.Equal(["helm.archive", "helm.exe"], Directory.GetFiles(dir).Select(Path.GetFileName).Order());
    }

    [Fact]
    public void One_file_comes_out_of_a_tar_gz()
    {
        var archive = Path.Combine(dir, "helm.archive");
        using (var file = File.Create(archive))
        using (var gzip = new GZipStream(file, CompressionLevel.Fastest))
        using (var tar = new TarWriter(gzip))
        {
            foreach (var (name, body) in new[] { ("./linux-amd64/README.md", "readme"), ("./linux-amd64/helm", "helm") })
                tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, name) { DataStream = new MemoryStream(Encoding.UTF8.GetBytes(body)) });
        }
        var target = Path.Combine(dir, "helm");

        Archives.Extract(archive, "linux-amd64/helm", target);

        Assert.Equal("helm", File.ReadAllText(target));
        if (!OperatingSystem.IsWindows()) Assert.True(File.GetUnixFileMode(target).HasFlag(UnixFileMode.UserExecute));
    }

    [Fact]
    public void An_archive_without_the_file_fails_and_leaves_nothing()
    {
        var archive = Path.Combine(dir, "helm.archive");
        using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create)) zip.CreateEntry("other/helm.exe");

        Assert.Throws<InvalidOperationException>(() => Archives.Extract(archive, "windows-amd64/helm.exe", Path.Combine(dir, "helm.exe")));
        Assert.Equal(["helm.archive"], Directory.GetFiles(dir).Select(Path.GetFileName));
    }

    [Fact]
    public void Docker_finds_a_package_manager_s_plugins_through_its_config_and_keeps_the_rest()
    {
        var updated = DockerPlugins.WithExtraDir("""{"credsStore":"wincred","cliPluginsExtraDirs":["C:\\other"]}""", @"C:\Users\me\AppData\Local\Microsoft\WinGet\Links");
        var config = JsonNode.Parse(updated!)!;

        Assert.Equal("wincred", config["credsStore"]!.GetValue<string>());
        Assert.Equal([@"C:\other", @"C:\Users\me\AppData\Local\Microsoft\WinGet\Links"], config["cliPluginsExtraDirs"]!.AsArray().Select(d => d!.GetValue<string>()));
        Assert.Null(DockerPlugins.WithExtraDir(updated, @"c:\users\me\appdata\local\microsoft\winget\links"));
        Assert.Null(DockerPlugins.WithExtraDir("{ not json", "/opt/homebrew/lib/docker/cli-plugins"));
        Assert.NotNull(DockerPlugins.WithExtraDir(null, "/opt/homebrew/lib/docker/cli-plugins"));
    }

    [Fact]
    public void Every_tool_has_a_winget_id_and_a_formula()
    {
        Assert.Equal(["Docker.DockerCLI", "Docker.DockerCompose", "Docker.Buildx", "Kubernetes.kind", "Kubernetes.kubectl", "Helm.Helm"], Tools.All.Select(t => t.Winget));
        Assert.Equal(["docker", "docker-compose", "docker-buildx", "kind", "kubernetes-cli", "helm"], Tools.All.Select(t => t.Brew));
        Assert.All(Tools.All, t => Assert.True(Enum.IsDefined(typeof(Component), t.Id)));
    }
}
