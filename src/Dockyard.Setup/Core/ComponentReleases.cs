using System.Net;
using System.Text.RegularExpressions;

namespace Dockyard.Core;

// Dockyard's own components' releases: which one is the latest that may be installed, and its files. Each host makes its
// own from what it has installed, whether prereleases count and the folder --assets names; none of them has a default.
// held: the version the user holds one of them at, which then counts as its latest.
sealed class ComponentReleases(Func<string, Task<SemVer?>> installed, Func<bool> includePrereleases, string? localAssets, HttpClient http, Func<Component, SemVer?> held)
{
    // The installed version of a component (cli, dashboard, tray, engine), or null when it is not there.
    public static Func<string, Task<SemVer?>> InstalledOn(Func<Component, Task<SemVer?>> installed) => component =>
        ComponentIndex.ComponentOf(component) is { } id ? installed(id) : Task.FromResult<SemVer?>(null);

    SemVer? HeldAt(string component) => ComponentIndex.ComponentOf(component) is { } id ? held(id) : null;

    // A host's, from what it has installed of Dockyard's apps, with the user's choice of prereleases as settings.json says it
    // at each check.
    public static ComponentReleases For(Func<Component, Task<SemVer?>> installed, string? localAssets, HttpClient http, Func<Component, SemVer?> held) =>
        new(InstalledOn(installed), () => Settings.Load().IncludePrereleases, localAssets, http, held);

    // --assets: Dockyard's own files from a folder the user named, for offline installs and for testing a build before its
    // release. Never the installer's own folder by itself: that is usually Downloads, where any web page can leave a file.
    public string? LocalAssets => localAssets;

    public string? LocalAsset(string pattern) => localAssets is null ? null
        : Directory.EnumerateFiles(localAssets).Where(f => Regex.IsMatch(Path.GetFileName(f), pattern))
            .OrderByDescending(f => SemVer.Find(Path.GetFileName(f))).FirstOrDefault();

    async Task<SemVer?> VersionOf(string component) =>
        ComponentIndex.VersionOf(component, await installed(component), ThisApp.Current, Paths.AppVersion);

    async Task<Dictionary<string, ComponentIndex.ComponentEntry>> Index() =>
        await GetTextIfFound(ComponentIndex.AssetUrl(Paths.Repo, "index", "components.json")) is { } json ? ComponentIndex.Parse(json, includePrereleases()) : [];

    async Task<bool> RequirementsMet(ComponentIndex.ComponentEntry entry)
    {
        Dictionary<string, SemVer?> versions = [];
        foreach (var name in entry.Requires.Keys) versions[name] = await VersionOf(name);
        return ComponentIndex.RequirementsMet(entry, versions.GetValueOrDefault);
    }

    // A component's latest release, or null when the index does not name it.
    public async Task<ComponentIndex.ComponentEntry?> LatestComponent(string component) =>
        (await Index()).GetValueOrDefault(component);

    public async Task<Release?> LatestComponentAsset(string component, string assetPattern)
    {
        if (HeldAt(component) is { } chosen) return await ReleaseAt(component, assetPattern, chosen);
        if (await LatestComponent(component) is not { } entry) return null;
        if (await GetTextIfFound(ComponentIndex.AssetUrl(Paths.Repo, entry.Tag, "SHA256SUMS")) is not { } sums) return null;
        return Checksums.Names(sums).FirstOrDefault(n => Regex.IsMatch(n, assetPattern)) is { } asset
            ? new Release(entry.Version, entry.Tag, ComponentIndex.AssetUrl(Paths.Repo, entry.Tag, asset)) { Requires = entry.Requires }
            : null;
    }

    // What it requires is known while it is the one in the index, and only warned of: the version is the user's own choice.
    async Task<Release> ReleaseAt(string component, string assetPattern, SemVer version)
    {
        var tag = ComponentIndex.ComponentTag(component, version.ToString());
        var sums = await GetTextIfFound(ComponentIndex.AssetUrl(Paths.Repo, tag, "SHA256SUMS")) ?? throw new InvalidOperationException($"There is no {component} release {version}");
        var asset = Checksums.Names(sums).FirstOrDefault(n => Regex.IsMatch(n, assetPattern)) ?? throw new InvalidOperationException($"The {component} release {version} has nothing for this system");
        var requires = await LatestComponent(component) is { } entry && entry.Version == version ? entry.Requires : null;
        return new Release(version, tag, ComponentIndex.AssetUrl(Paths.Repo, tag, asset)) { Requires = requires };
    }

    public async Task<bool> HasRelease(string component, SemVer version, string assetPattern) =>
        await GetTextIfFound(ComponentIndex.AssetUrl(Paths.Repo, ComponentIndex.ComponentTag(component, version.ToString()), "SHA256SUMS")) is { } sums
        && Checksums.Names(sums).Any(n => Regex.IsMatch(n, assetPattern));

    public Task<string> DownloadImage(string targetDir) => DownloadComponentAsset(ComponentIndex.EngineComponent, ComponentIndex.ImageAsset, targetDir);

    // The release of the component that owns the asset: the one named; otherwise that component's version here, so what is
    // added matches what is installed; otherwise the version the user holds it at, or its latest. Without a release named, a file given with --assets wins.
    public async Task<string> DownloadComponentAsset(string component, string assetPattern, string targetDir, string? tag = null)
    {
        if (tag is null && LocalAsset(assetPattern) is { } local)
        {
            Directory.CreateDirectory(targetDir);
            var copy = Path.Combine(targetDir, Path.GetFileName(local));
            File.Copy(local, copy, overwrite: true);
            return copy;
        }
        var release = ComponentIndex.ReleaseTag(component, await VersionOf(component), tag) ?? ComponentIndex.ReleaseTag(component, HeldAt(component), tag: null) ?? (await LatestRequirementsMet(component)).Tag;
        return await DownloadReleaseAsset(release, assetPattern, targetDir);
    }

    // The version DownloadComponentAsset would fetch for a component, with neither a tag nor --assets.
    public async Task<SemVer> VersionToDownload(string component) =>
        await VersionOf(component) is { } pinned && pinned != ComponentIndex.Development ? pinned : HeldAt(component) ?? (await LatestRequirementsMet(component)).Version;

    // The index holds one release per component, so the newest one that fits is the latest, or none.
    async Task<ComponentIndex.ComponentEntry> LatestRequirementsMet(string component)
    {
        var entry = await LatestComponent(component)
            ?? throw new InvalidOperationException($"Could not read which {component} release is the latest (components.json on the release tagged index); check the connection to github.com, or pass the files with --assets");
        if (await RequirementsMet(entry)) return entry;
        var needed = string.Join(", ", entry.Requires.Select(r => $"{r.Key} {r.Value}"));
        throw new InvalidOperationException($"The latest {component} release needs {needed}; update that first, then try again");
    }

    async Task<string> DownloadReleaseAsset(string release, string assetPattern, string targetDir)
    {
        var sums = await GetText(ComponentIndex.AssetUrl(Paths.Repo, release, "SHA256SUMS"));
        var asset = Checksums.Names(sums).FirstOrDefault(n => Regex.IsMatch(n, assetPattern))
            ?? throw new InvalidOperationException($"Release {release} has no {assetPattern}");
        Directory.CreateDirectory(targetDir);
        var target = Path.Combine(targetDir, asset);
        await Downloads.File(http, ComponentIndex.AssetUrl(Paths.Repo, release, asset), target);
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
        Downloads.EnsureSuccess(response, url);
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
