using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Dockyard.Core;
using Dockyard.Hosts;

namespace Dockyard.Setup.Tests;

// #475: an engine release reaches every install by itself, through dockyard update and the dashboard's Updates alike,
// with no release of the CLI or the dashboard. It comes from the engine release's own assets, checked against its
// SHA256SUMS.
[Trait("Kind", "Unit")]
[Trait("Kind", "Integration")]
[Trait("Component", "EngineUpdate")]
[Trait("Component", "Updates")]
public sealed class EngineUpdateTests : IDisposable
{
    const string Base = "https://github.com/byhofman/dockyard/releases";
    readonly TempSettings settings = new();
    readonly FakeGitHub github = new();
    readonly string dir = Directory.CreateTempSubdirectory("dy-engine").FullName;

    public void Dispose()
    {
        settings.Dispose();
        Directory.Delete(dir, recursive: true);
    }

    static FakeHost WithEngine() => new()
    {
        Installed = true,
        Components = [new(Component.DockyardCli, "Dockyard CLI"), new(Component.DockyardEngine, "Dockyard engine"), new(Component.Dashboard, "Dashboard", Flag: "dashboard")],
        Newest = new Version(1, 0, 0),
        NewestOf = { [Component.DockyardEngine] = new Version(1, 0, 1) },
    };

    [Fact]
    public async Task An_engine_release_alone_is_offered_as_Dockyard_s_and_dockyard_update_installs_it()
    {
        var host = WithEngine();
        var setup = Facade.For(host, settings);

        var checks = await setup.CheckUpdates(CancellationToken.None);
        await setup.UpdateAvailable(checks, new ProgressLines());

        var engine = Assert.Single(checks, c => c.Row.CanUpdate).Row;
        Assert.Equal(("DockyardEngine", "Dockyard", "1.0.0", "1.0.1"), (engine.Id, engine.Group, engine.Installed, engine.Newest));
        Assert.Equal(["update DockyardEngine"], host.Calls);
    }

    [Fact]
    public async Task The_dashboard_applies_an_engine_release_itself_and_hands_nothing_over()
    {
        var host = WithEngine();
        host.DashboardExe = "/apps/dockyard-dashboard";
        List<string> handedOff = [];
        var exits = 0;
        var setup = new DockyardSetup(host, settings.Settings, ShellProfilesFor.Nothing)
        {
            Caller = Component.Dashboard,
            HandOff = (exe, args, _, _) => { handedOff.Add(exe); return Task.FromResult(DockyardSetup.Ok); },
            AppExists = _ => true,
            Errors = settings.Errors,
            ClusterFolder = settings.ClusterFolder,
            DashboardOpen = () => false,
            Kubeconfig = settings.Kubeconfig,
        };
        setup.ExitRequested += () => exits++;

        await setup.Update(null, new ProgressLines());

        Assert.Equal(["update DockyardEngine"], host.Calls);
        Assert.Empty(handedOff);
        Assert.Equal(0, exits);
    }

    [Fact]
    public async Task The_engine_s_installed_release_pins_what_is_downloaded_for_it()
    {
        Component? asked = null;
        var installedOn = ComponentReleases.InstalledOn(c => { asked = c; return Task.FromResult<SemVer?>(new SemVer(0, 15, 0)); });

        Assert.Equal(new SemVer(0, 15, 0), await installedOn(ComponentIndex.EngineComponent));
        Assert.Equal(Component.DockyardEngine, asked);
    }

    [Theory]
    [InlineData("VERSION=0.15.1\nDOCKER_VERSION=29.1.3\n", "0.15.1")]
    [InlineData("DOCKER_VERSION=29.1.3\nVERSION=0.16.0-rc.1\n", "0.16.0-rc.1")]
    [InlineData("DOCKER_VERSION=29.1.3\n", null)]
    public void An_engine_s_release_is_its_VERSION_line_and_never_Docker_s(string release, string? expected) =>
        Assert.Equal(expected, EngineRelease.Version(release)?.ToString());

    [Theory]
    [InlineData("dockyard-guest-0.15.1-x86_64.tar.gz", "0.15.1")]
    [InlineData("/tmp/x/dockyard-vm-0.16.0-aarch64.tar.gz", "0.16.0")]
    [InlineData("dockyard-guest-0.16.0-rc.1-x86_64.tar.gz", "0.16.0-rc.1")]
    public void An_engine_asset_names_its_release(string asset, string expected) =>
        Assert.Equal(expected, EngineRelease.OfAsset(asset).ToString());

    [Theory]
    [InlineData("dockyard-guest-0.15.1-x86_64.tar.gz", true)]
    [InlineData("dockyard-guest-guest-x86_64.tar.gz", false)]
    [InlineData("dockyard-linux-0.15.1-x86_64.tar.gz", false)]
    public void The_guest_bundle_has_an_asset_of_its_own(string asset, bool matches) =>
        Assert.Equal(matches, System.Text.RegularExpressions.Regex.IsMatch(asset, ComponentIndex.GuestAsset));

    // The Mac's VM files, as the engine release publishes them: a tarball with dockyard-release at its root.
    static byte[] VmTarball(string version)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Fastest, leaveOpen: true))
        using (var tar = new TarWriter(gzip, TarEntryFormat.Pax))
        {
            foreach (var (name, text) in new[] { ("./dockyard-release", $"VERSION={version}\nDOCKER_VERSION=29.1.3\n"), ("./kernel", "kernel"), ("./root.img", "root") })
                tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, name) { DataStream = new MemoryStream(Encoding.UTF8.GetBytes(text)) });
        }
        return output.ToArray();
    }

    void ServeEngine(string version, byte[] tarball, string? sum = null)
    {
        var asset = $"dockyard-vm-{version}-aarch64.tar.gz";
        github.Serve($"{Base}/download/index/components.json", $$"""{ "cli": { "version": "0.15.0", "tag": "cli/v0.15.0" }, "engine": { "version": "{{version}}", "tag": "engine/v{{version}}" } }""");
        github.Serve($"{Base}/download/engine/v{version}/SHA256SUMS", $"{sum ?? Convert.ToHexStringLower(SHA256.HashData(tarball))}  {asset}\n");
        github.Serve($"{Base}/download/engine/v{version}/{asset}", tarball);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("macos")]
    // Releases that know of no installed app and no prerelease choice, so nothing of this Mac's install or settings counts.
    MacComponents Mac()
    {
        var http = new HttpClient(github, disposeHandler: false);
        return new(ProcessRunner.Instance, http, releases: new ComponentReleases(_ => Task.FromResult<SemVer?>(null), () => false, null, http, _ => null));
    }

    [System.Runtime.Versioning.SupportedOSPlatform("macos")]
    [Fact]
    public async Task On_a_Mac_the_newest_engine_release_s_VM_files_are_checked_and_put_in_place()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "the Mac's VM files");
        ServeEngine("0.16.0", VmTarball("0.16.0"));
        var target = Path.Combine(dir, "vm");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, EngineRelease.File), "VERSION=0.15.0\n");
        List<string> log = [];

        var latest = await Mac().Latest(Component.DockyardEngine);
        await Mac().PlaceEngine(log.Add, latest!.Tag, target);

        Assert.Equal(("engine/v0.16.0", "0.16.0"), (latest.Tag, latest.Version.ToString()));
        Assert.Equal(new SemVer(0, 16, 0), EngineRelease.Version(File.ReadAllText(Path.Combine(target, EngineRelease.File))));
        Assert.Equal("root", File.ReadAllText(Path.Combine(target, "root.img")));
        Assert.False(Directory.Exists(target + ".new"));
        Assert.Contains($"Installed the VM files of engine 0.16.0 in {target}", log);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("macos")]
    [Fact]
    public async Task On_a_Mac_VM_files_that_do_not_match_their_checksum_change_nothing()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "the Mac's VM files");
        ServeEngine("0.16.0", VmTarball("0.16.0"), sum: new string('0', 64));
        var target = Path.Combine(dir, "vm");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, EngineRelease.File), "VERSION=0.15.0\n");

        await Assert.ThrowsAnyAsync<Exception>(() => Mac().PlaceEngine(_ => { }, "engine/v0.16.0", target));

        Assert.Equal("VERSION=0.15.0\n", File.ReadAllText(Path.Combine(target, EngineRelease.File)));
        Assert.False(Directory.Exists(target + ".new"));
    }

    [System.Runtime.Versioning.SupportedOSPlatform("macos")]
    [Fact]
    public async Task On_a_Mac_a_tarball_without_a_release_file_is_no_engine_and_changes_nothing()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "the Mac's VM files");
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Fastest, leaveOpen: true))
        using (var tar = new TarWriter(gzip, TarEntryFormat.Pax))
            tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, "./kernel") { DataStream = new MemoryStream("k"u8.ToArray()) });
        ServeEngine("0.16.0", output.ToArray());
        var target = Path.Combine(dir, "vm");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, EngineRelease.File), "VERSION=0.15.0\n");

        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => Mac().PlaceEngine(_ => { }, "engine/v0.16.0", target));

        Assert.Contains("holds no dockyard-release", e.Message);
        Assert.Equal("VERSION=0.15.0\n", File.ReadAllText(Path.Combine(target, EngineRelease.File)));
    }

    [Fact]
    public async Task An_engine_release_without_the_asset_this_system_needs_is_not_offered()
    {
        github.Serve($"{Base}/download/index/components.json", """{ "engine": { "version": "0.15.1", "tag": "engine/v0.15.1" } }""");
        github.Serve($"{Base}/download/engine/v0.15.1/SHA256SUMS", $"{new string('1', 64)}  dockyard-vm-0.15.1-aarch64.tar.gz\n");
        var releases = new ComponentReleases(_ => Task.FromResult<SemVer?>(null), () => false, null, new HttpClient(github, disposeHandler: false), _ => null);

        Assert.Null(await releases.LatestComponentAsset(ComponentIndex.EngineComponent, ComponentIndex.GuestAsset));
        Assert.NotNull(await releases.LatestComponentAsset(ComponentIndex.EngineComponent, ComponentIndex.VmAsset));
    }
}
