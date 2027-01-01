using System.Net;
using System.Security.Cryptography;
using System.Text;
using Dockyard.Core;
using Dockyard.Hosts;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Unit")]
[Trait("Kind", "Architecture")]
[Trait("Component", "Updates")]
public sealed class ComponentReleasesTests : IDisposable
{
    const string Base = "https://github.com/byhofman/dockyard/releases";
    readonly FakeGitHub github = new();
    readonly string dir = Directory.CreateTempSubdirectory().FullName;
    Func<string, Task<SemVer?>> installed = _ => Task.FromResult<SemVer?>(null);
    string? assets;

    // This test's own, as each host has its own.
    ComponentReleases Releases => new(installed, () => false, assets, new HttpClient(github, disposeHandler: false), _ => null);

    public void Dispose() => Directory.Delete(dir, recursive: true);

    static string Sum(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

    void ServeRelease(string tag, string asset, string content, string? sums = null)
    {
        github.Serve($"{Base}/download/{tag}/SHA256SUMS", sums ?? $"{Sum(content)}  {asset}\n");
        github.Serve($"{Base}/download/{tag}/{asset}", content);
    }

    [Fact]
    public async Task A_component_s_latest_release_comes_from_the_index_and_its_checksums_without_the_api()
    {
        github.Serve($"{Base}/download/index/components.json", """{ "cli": { "version": "1.2.3", "tag": "cli/1.2.3" }, "tray": { "version": "1.1.0", "tag": "tray/1.1.0" } }""");
        ServeRelease("cli/1.2.3", "dockyard_1.2.3_amd64.deb", "app");
        ServeRelease("tray/1.1.0", "Dockyard.Tray.zip", "tray");

        var release = await Releases.LatestComponentAsset(ComponentIndex.CliComponent, LinuxLayout.AppPackage("apt"));
        var tray = await Releases.LatestComponentAsset(ComponentIndex.TrayComponent, ComponentIndex.TrayZipPattern);

        Assert.Equal(new Version(1, 2, 3), release!.Version);
        Assert.Equal("cli/1.2.3", release.Tag);
        Assert.Equal($"{Base}/download/cli/1.2.3/dockyard_1.2.3_amd64.deb", release.DownloadUrl);
        Assert.Equal("tray/1.1.0", tray!.Tag);
        Assert.DoesNotContain(github.Requested, url => url.Contains("api.github.com"));
    }

    [Theory]
    [InlineData("Dockyard.Tray.zip", true)]
    [InlineData("dockyard-tray-windows-x64.exe", false)]
    [InlineData("Dockyard.Dashboard.zip", false)]
    [InlineData("dockyard-windows-x64.exe", false)]
    public void The_Windows_tray_is_found_by_its_own_asset_name(string asset, bool matches) =>
        Assert.Equal(matches, System.Text.RegularExpressions.Regex.IsMatch(asset, ComponentIndex.TrayZipPattern));

    [Fact]
    public async Task Without_its_component_in_the_index_nothing_is_downloaded()
    {
        github.Serve($"{Base}/download/index/components.json", """{ "tray": { "version": "1.1.0", "tag": "tray/1.1.0" } }""");

        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => Releases.DownloadComponentAsset(ComponentIndex.EngineComponent, ComponentIndex.ImageAsset, dir));

        Assert.Contains("which engine release is the latest", e.Message);
    }

    [Fact]
    public async Task An_asset_comes_from_the_installed_release_of_the_component_that_owns_it()
    {
        github.Serve($"{Base}/download/index/components.json", """{ "cli": { "version": "3.0.0", "tag": "cli/3.0.0" }, "dashboard": { "version": "3.0.0", "tag": "dashboard/3.0.0" } }""");
        ServeRelease("dashboard/v1.1.0", "Dockyard.Dashboard.zip", "installed dashboard");
        installed = c => Task.FromResult<SemVer?>(c == ComponentIndex.DashboardComponent ? new Version(1, 1, 0) : new Version(2, 0, 0));

        var file = await Releases.DownloadComponentAsset(ComponentIndex.DashboardComponent, ComponentIndex.DashboardZipPattern, dir);

        Assert.Equal("installed dashboard", File.ReadAllText(file));
        Assert.DoesNotContain(github.Requested, url => url.Contains("/cli/"));
    }

    [Fact]
    public async Task A_component_that_is_not_there_comes_from_its_latest_release()
    {
        github.Serve($"{Base}/download/index/components.json", """{ "cli": { "version": "2.0.0", "tag": "cli/2.0.0" }, "engine": { "version": "1.4.0", "tag": "engine/1.4.0" } }""");
        ServeRelease("engine/1.4.0", "dockyard-vm-1.4.0-aarch64.tar.gz", "vm");
        installed = c => Task.FromResult<SemVer?>(c == ComponentIndex.CliComponent ? new Version(2, 0, 0) : null);

        var file = await Releases.DownloadComponentAsset(ComponentIndex.EngineComponent, ComponentIndex.VmAsset, dir);

        Assert.Equal("vm", File.ReadAllText(file));
    }

    [Fact]
    public async Task The_latest_release_of_a_component_that_is_not_there_waits_for_what_it_requires()
    {
        github.Serve($"{Base}/download/index/components.json", """{ "cli": { "version": "2.0.0", "tag": "cli/2.0.0" }, "engine": { "version": "1.4.0", "tag": "engine/1.4.0", "requires": { "cli": "3.0.0" } } }""");
        ServeRelease("engine/1.4.0", "dockyard-vm-1.4.0-aarch64.tar.gz", "vm");
        installed = c => Task.FromResult<SemVer?>(c == ComponentIndex.CliComponent ? new Version(2, 0, 0) : null);

        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => Releases.DownloadComponentAsset(ComponentIndex.EngineComponent, ComponentIndex.VmAsset, dir));

        Assert.Contains("cli 3.0.0", e.Message);
        Assert.DoesNotContain(github.Requested, url => url.Contains("engine/1.4.0/dockyard-vm"));
    }

    [Fact]
    public async Task A_local_asset_wins_over_what_the_latest_release_requires()
    {
        github.Serve($"{Base}/download/index/components.json", """{ "engine": { "version": "1.4.0", "tag": "engine/1.4.0", "requires": { "cli": "3.0.0" } } }""");
        File.WriteAllText(Path.Combine(dir, "dockyard-vm-1.4.0-aarch64.tar.gz"), "local");
        var target = Directory.CreateTempSubdirectory().FullName;
        assets = dir;
        installed = c => Task.FromResult<SemVer?>(c == ComponentIndex.CliComponent ? new Version(2, 0, 0) : null);
        try { Assert.Equal("local", File.ReadAllText(await Releases.DownloadComponentAsset(ComponentIndex.EngineComponent, ComponentIndex.VmAsset, target))); }
        finally { Directory.Delete(target, recursive: true); }
    }

    [Fact]
    public async Task A_named_release_wins_over_the_installed_one_and_over_local_files()
    {
        ServeRelease("tray/1.3.0", "Dockyard.Tray.zip", "named");
        File.WriteAllText(Path.Combine(dir, "Dockyard.Tray.zip"), "local");
        var target = Directory.CreateTempSubdirectory().FullName;
        assets = dir;
        installed = _ => Task.FromResult<SemVer?>(new Version(1, 0, 0));
        try
        {
            Assert.Equal("named", File.ReadAllText(await Releases.DownloadComponentAsset(ComponentIndex.TrayComponent, ComponentIndex.TrayZipPattern, target, tag: "tray/1.3.0")));
            Assert.Equal("local", File.ReadAllText(await Releases.DownloadComponentAsset(ComponentIndex.TrayComponent, ComponentIndex.TrayZipPattern, Path.Combine(target, "again"))));
        }
        finally { Directory.Delete(target, recursive: true); }
    }

    [Fact]
    public async Task An_update_waits_until_every_component_it_requires_is_new_enough()
    {
        github.Serve($"{Base}/download/index/components.json",
            """{ "dashboard": { "version": "2.0.0", "tag": "dashboard/2.0.0", "requires": { "cli": "2.0.0", "tray": "1.5.0" } } }""");
        ServeRelease("dashboard/2.0.0", "Dockyard.Dashboard.zip", "dashboard");
        Dictionary<string, Version> versions = new() { [ComponentIndex.CliComponent] = new(2, 0, 0), [ComponentIndex.TrayComponent] = new(1, 4, 0) };
        installed = c => Task.FromResult<SemVer?>(versions.GetValueOrDefault(c));

        Assert.Null(await Releases.LatestComponentAsset(ComponentIndex.DashboardComponent, ComponentIndex.DashboardZipPattern));
        versions[ComponentIndex.TrayComponent] = new(1, 5, 0);
        Assert.Equal("dashboard/2.0.0", (await Releases.LatestComponentAsset(ComponentIndex.DashboardComponent, ComponentIndex.DashboardZipPattern))!.Tag);
    }

    [Fact]
    public async Task A_download_finds_the_asset_by_pattern_and_verifies_it()
    {
        ServeRelease("cli/1.2.3", "dockyard-linux-1.2.3-x86_64.tar.gz", "image");

        var file = await Releases.DownloadComponentAsset(ComponentIndex.EngineComponent, ComponentIndex.ImageAsset, dir, tag: "cli/1.2.3");

        Assert.Equal("image", File.ReadAllText(file));
        Assert.DoesNotContain(github.Requested, url => url.Contains("api.github.com"));
    }

    [Fact]
    public async Task A_download_that_does_not_match_its_checksum_is_removed()
    {
        ServeRelease("cli/1.2.3", "dockyard-windows-x64.exe", "tampered", sums: $"{Sum("original")}  dockyard-windows-x64.exe\n");

        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => Releases.DownloadComponentAsset(ComponentIndex.CliComponent, ComponentIndex.CliAssetPattern, dir, tag: "cli/1.2.3"));

        Assert.Contains("Checksum mismatch", e.Message);
        Assert.Empty(Directory.GetFiles(dir));
    }

    [Fact]
    public async Task An_asset_the_checksums_do_not_list_is_named_in_the_error()
    {
        ServeRelease("cli/1.2.3", "dockyard-windows-x64.exe", "app");

        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => Releases.DownloadComponentAsset(ComponentIndex.CliComponent, @"^other\.zip$", dir, tag: "cli/1.2.3"));

        Assert.Equal(@"Release cli/1.2.3 has no ^other\.zip$", e.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task A_refused_request_says_so_in_words_and_counts_as_rate_limited(HttpStatusCode status)
    {
        github.Refuse = status;

        var e = await Assert.ThrowsAsync<HttpRequestException>(() => Releases.LatestComponentAsset(ComponentIndex.CliComponent, ComponentIndex.CliAssetPattern));

        Assert.True(Downloads.IsRateLimited(e));
        Assert.Contains("github.com is refusing or limiting requests", e.Message);
        Assert.DoesNotContain("net_http", e.Message);
    }

    [Fact]
    public async Task Any_other_failure_names_what_could_not_be_fetched()
    {
        var e = await Assert.ThrowsAsync<HttpRequestException>(() => Releases.DownloadComponentAsset(ComponentIndex.CliComponent, ComponentIndex.CliAssetPattern, dir, tag: "cli/9.9.9"));

        Assert.False(Downloads.IsRateLimited(e));
        Assert.Equal($"Could not get {Base}/download/cli/9.9.9/SHA256SUMS: github.com answered 404 (NotFound).", e.Message);
    }

    [Fact]
    public void Nothing_local_is_used_unless_a_folder_was_named()
    {
        File.WriteAllText(Path.Combine(dir, "dockyard-linux-9.9.9-x86_64.tar.gz"), "planted");
        assets = null;

        Assert.Null(Releases.LocalAsset(ComponentIndex.ImageAsset));
    }

    [Fact]
    public void A_named_folder_gives_its_newest_matching_file()
    {
        File.WriteAllText(Path.Combine(dir, "dockyard-linux-0.4.0-x86_64.tar.gz"), "");
        File.WriteAllText(Path.Combine(dir, "dockyard-linux-0.10.0-x86_64.tar.gz"), "");
        assets = dir;
        try
        {
            Assert.Equal(Path.Combine(dir, "dockyard-linux-0.10.0-x86_64.tar.gz"), Releases.LocalAsset(ComponentIndex.ImageAsset));
        }
        finally
        {
            assets = null;
        }
    }
    // #290: two setups in one process, such as two tests or the facade and the elevated step, each keep what they were made with.
    [Fact]
    public async Task Each_setup_s_releases_go_by_its_own_installed_versions_and_prerelease_choice()
    {
        github.Serve($"{Base}/download/index/components.json", """
            { "dashboard": { "version": "2.0.0", "tag": "dashboard/2.0.0", "requires": { "cli": "3.0.0" },
                             "prerelease": { "version": "2.1.0-beta.1", "tag": "dashboard/2.1.0-beta.1", "requires": { "cli": "3.0.0" } } } }
            """);
        ServeRelease("dashboard/2.0.0", "Dockyard.Dashboard.zip", "stable");
        ServeRelease("dashboard/2.1.0-beta.1", "Dockyard.Dashboard.zip", "beta");
        ComponentReleases With(string cli, bool prereleases) =>
            new(c => Task.FromResult<SemVer?>(c == ComponentIndex.CliComponent ? SemVer.Find(cli) : null), () => prereleases, null, new HttpClient(github, disposeHandler: false), _ => null);
        var old = With("2.0.0", prereleases: false);
        var stable = With("3.0.0", prereleases: false);
        var beta = With("3.0.0", prereleases: true);

        var found = await Task.WhenAll(Enumerable.Range(0, 20).Select(i =>
            (i % 3 == 0 ? old : i % 3 == 1 ? stable : beta).LatestComponentAsset(ComponentIndex.DashboardComponent, ComponentIndex.DashboardZipPattern)));

        for (var i = 0; i < found.Length; i++)
            Assert.Equal(i % 3 == 0 ? null : i % 3 == 1 ? "dashboard/2.0.0" : "dashboard/2.1.0-beta.1", found[i]?.Tag);
    }

    [Fact]
    public async Task A_component_held_at_a_version_gets_that_release_whatever_it_requires_and_one_that_is_not_there_says_so()
    {
        github.Serve($"{Base}/download/index/components.json", """{ "tray": { "version": "2.0.0", "tag": "tray/v2.0.0" } }""");
        ServeRelease("tray/v1.5.0", "Dockyard.Tray.zip", "held");
        ComponentReleases Held(SemVer version) =>
            new(_ => Task.FromResult<SemVer?>(null), () => false, null, new HttpClient(github, disposeHandler: false), id => id == Component.Tray ? version : null);
        var held = Held(new(1, 5, 0));
        var target = Directory.CreateTempSubdirectory().FullName;
        try
        {
            Assert.Equal("tray/v1.5.0", (await held.LatestComponentAsset(ComponentIndex.TrayComponent, ComponentIndex.TrayZipPattern))?.Tag);
            Assert.Equal("held", File.ReadAllText(await held.DownloadComponentAsset(ComponentIndex.TrayComponent, ComponentIndex.TrayZipPattern, target)));
            Assert.True(await held.HasRelease(ComponentIndex.TrayComponent, new(1, 5, 0), ComponentIndex.TrayZipPattern));
            Assert.False(await held.HasRelease(ComponentIndex.TrayComponent, new(9, 9, 9), ComponentIndex.TrayZipPattern));
            Assert.False(await held.HasRelease(ComponentIndex.TrayComponent, new(1, 5, 0), @"^dockyard-tray_[\d.]+_amd64\.deb$"));
            var missing = await Assert.ThrowsAsync<InvalidOperationException>(() => Held(new(9, 9, 9)).LatestComponentAsset(ComponentIndex.TrayComponent, ComponentIndex.TrayZipPattern));
            Assert.Equal("There is no tray release 9.9.9", missing.Message);
        }
        finally { Directory.Delete(target, recursive: true); }
    }

    [Fact]
    public async Task Each_setup_takes_files_only_from_its_own_assets_folder()
    {
        File.WriteAllText(Path.Combine(dir, "Dockyard.Tray.zip"), "local");
        var target = Directory.CreateTempSubdirectory().FullName;
        var withFolder = new ComponentReleases(_ => Task.FromResult<SemVer?>(null), () => false, dir, new HttpClient(github, disposeHandler: false), _ => null);
        var without = new ComponentReleases(_ => Task.FromResult<SemVer?>(null), () => false, null, new HttpClient(github, disposeHandler: false), _ => null);
        try
        {
            Assert.Equal("local", File.ReadAllText(await withFolder.DownloadComponentAsset(ComponentIndex.TrayComponent, ComponentIndex.TrayZipPattern, target)));
            Assert.Null(without.LocalAsset(ComponentIndex.TrayZipPattern));
            await Assert.ThrowsAsync<InvalidOperationException>(() => without.DownloadComponentAsset(ComponentIndex.TrayComponent, ComponentIndex.TrayZipPattern, Path.Combine(target, "none")));
        }
        finally { Directory.Delete(target, recursive: true); }
    }

    [Fact]
    public void Nothing_about_releases_is_process_wide_and_nothing_has_a_default()
    {
        const System.Reflection.BindingFlags Static = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        foreach (var type in new[] { typeof(ComponentIndex), typeof(ComponentReleases), typeof(Downloads), typeof(PinnedDownloads), typeof(Pinned), typeof(DockerReleases), typeof(DockyardSetup) })
        {
            Assert.DoesNotContain(type.GetFields(Static), f => !f.IsLiteral && !f.IsInitOnly);
            Assert.DoesNotContain(type.GetProperties(Static), p => p.SetMethod is not null);
        }
        Assert.DoesNotContain(typeof(DockyardSetup).Assembly.GetTypes().SelectMany(t => t.GetFields(Static | System.Reflection.BindingFlags.DeclaredOnly)), f => f.FieldType == typeof(HttpClient));
        var constructor = Assert.Single(typeof(ComponentReleases).GetConstructors());
        Assert.All(constructor.GetParameters(), p => Assert.False(p.HasDefaultValue));
        Assert.All(Assert.Single(typeof(PinnedDownloads).GetConstructors()).GetParameters(), p => Assert.False(p.HasDefaultValue));
    }
}
