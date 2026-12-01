using System.Net;
using System.Text.RegularExpressions;
using Dockyard.Hosts;

namespace Dockyard.Core;

// Dockyard's own components' releases: which one is the latest that may be installed, and its files. Each host makes its
// own from what it has installed, whether prereleases count and the folder --assets names; none of them has a default.
sealed class ComponentReleases(Func<string, Task<SemVer?>> installed, Func<bool> includePrereleases, string? localAssets, HttpClient? client = null)
{
    readonly HttpClient http = client ?? Updates.Http;

    // The installed version of a component (cli, dashboard, tray, engine), or null when it is not there. The engine's release
    // version is not what its installed version is (Docker's), so it goes by its latest.
    public static Func<string, Task<SemVer?>> InstalledOn(Func<Component, Task<SemVer?>> installed) => component => component switch
    {
        Updates.CliComponent => installed(Component.DockyardCli),
        Updates.DashboardComponent => installed(Component.Dashboard),
        Updates.TrayComponent => installed(Component.Tray),
        _ => Task.FromResult<SemVer?>(null),
    };

    // A host's, from what it has installed of Dockyard's apps, with the user's choice of prereleases as settings.json says it
    // at each check.
    public static ComponentReleases For(Func<Component, Task<SemVer?>> installed, string? localAssets) =>
        new(InstalledOn(installed), () => Settings.Load().IncludePrereleases, localAssets);

    // --assets: Dockyard's own files from a folder the user named, for offline installs and for testing a build before its
    // release. Never the installer's own folder by itself: that is usually Downloads, where any web page can leave a file.
    public string? LocalAssets => localAssets;

    public string? LocalAsset(string pattern) => localAssets is null ? null
        : Directory.EnumerateFiles(localAssets).Where(f => Regex.IsMatch(Path.GetFileName(f), pattern))
            .OrderByDescending(f => Updates.ParseOwnVersion(Path.GetFileName(f))).FirstOrDefault();

    async Task<SemVer?> VersionOf(string component) =>
        Updates.VersionOf(component, await installed(component), ThisApp.Current, Paths.AppVersion);

    async Task<Dictionary<string, Updates.ComponentEntry>> Index() =>
        await GetTextIfFound(Updates.AssetUrl(Paths.Repo, "index", "components.json")) is { } json ? Updates.ParseIndex(json, includePrereleases()) : [];

    async Task<bool> RequirementsMet(Updates.ComponentEntry entry)
    {
        Dictionary<string, SemVer?> versions = [];
        foreach (var name in entry.Requires.Keys) versions[name] = await VersionOf(name);
        return Updates.RequirementsMet(entry, versions.GetValueOrDefault);
    }

    // A component's latest release, or null when the index does not name it.
    public async Task<Updates.ComponentEntry?> LatestComponent(string component) =>
        (await Index()).GetValueOrDefault(component);

    public async Task<Release?> LatestComponentAsset(string component, string assetPattern)
    {
        if (await LatestComponent(component) is not { } entry) return null;
        if (!await RequirementsMet(entry)) return null;
        if (await GetTextIfFound(Updates.AssetUrl(Paths.Repo, entry.Tag, "SHA256SUMS")) is not { } sums) return null;
        return Checksums.Names(sums).FirstOrDefault(n => Regex.IsMatch(n, assetPattern)) is { } asset
            ? new Release(entry.Version, entry.Tag, Updates.AssetUrl(Paths.Repo, entry.Tag, asset))
            : null;
    }

    public Task<string> DownloadImage(string targetDir) => DownloadComponentAsset(Updates.EngineComponent, Updates.ImageAsset, targetDir);

    // The release of the component that owns the asset: the one named; otherwise that component's version here, so what is
    // added matches what is installed; otherwise its latest. Without a release named, a file given with --assets wins.
    public async Task<string> DownloadComponentAsset(string component, string assetPattern, string targetDir, string? tag = null)
    {
        if (tag is null && LocalAsset(assetPattern) is { } local)
        {
            Directory.CreateDirectory(targetDir);
            var copy = Path.Combine(targetDir, Path.GetFileName(local));
            File.Copy(local, copy, overwrite: true);
            return copy;
        }
        var release = Updates.ReleaseTag(component, await VersionOf(component), tag) ?? (await LatestRequirementsMet(component)).Tag;
        return await DownloadReleaseAsset(release, assetPattern, targetDir);
    }

    // The version DownloadComponentAsset would fetch for a component, with neither a tag nor --assets.
    public async Task<SemVer> VersionToDownload(string component) =>
        await VersionOf(component) is { } pinned && pinned != Updates.Development ? pinned : (await LatestRequirementsMet(component)).Version;

    // The index holds one release per component, so the newest one that fits is the latest, or none.
    async Task<Updates.ComponentEntry> LatestRequirementsMet(string component)
    {
        var entry = await LatestComponent(component)
            ?? throw new InvalidOperationException($"Could not read which {component} release is the latest (components.json on the release tagged index); check the connection to github.com, or pass the files with --assets");
        if (await RequirementsMet(entry)) return entry;
        var needed = string.Join(", ", entry.Requires.Select(r => $"{r.Key} {r.Value}"));
        throw new InvalidOperationException($"The latest {component} release needs {needed}; update that first, then try again");
    }

    async Task<string> DownloadReleaseAsset(string release, string assetPattern, string targetDir)
    {
        var sums = await GetText(Updates.AssetUrl(Paths.Repo, release, "SHA256SUMS"));
        var asset = Checksums.Names(sums).FirstOrDefault(n => Regex.IsMatch(n, assetPattern))
            ?? throw new InvalidOperationException($"Release {release} has no {assetPattern}");
        Directory.CreateDirectory(targetDir);
        var target = Path.Combine(targetDir, asset);
        await Updates.DownloadFile(Updates.AssetUrl(Paths.Repo, release, asset), target, http);
        try
        {
            Checksums.Verify(sums, target);
        }
        catch
        {
            File.Delete(target);
            throw;
        }
        return target;
    }

    async Task<string> GetText(string url)
    {
        using var response = await http.GetAsync(url);
        Updates.EnsureSuccess(response, url);
        return await response.Content.ReadAsStringAsync();
    }

    async Task<string?> GetTextIfFound(string url)
    {
        try
        {
            return await GetText(url);
        }
        catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }
}
