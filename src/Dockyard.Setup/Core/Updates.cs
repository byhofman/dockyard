using System.Net;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using Dockyard.Hosts;

namespace Dockyard.Core;

static partial class Updates
{
    public const string TrayZipPattern = @"^Dockyard\.Tray\.zip$";
    public const string ImageAsset = @"^dockyard-linux-[\d.]+-x86_64\.tar\.gz$";

    internal static HttpClient Http = CreateHttp();

    static HttpClient CreateHttp()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("dockyard");
        return http;
    }

    public static string Title(Component c) => c switch
    {
        Component.Engine => "Docker Engine (Windows)",
        Component.DockerCli => "Docker CLI",
        Component.Dashboard => "Dashboard",
        Component.Compose => "Docker Compose",
        Component.Buildx => "Docker Buildx",
        Component.LinuxEngine => "Docker Engine (Linux, WSL)",
        Component.DockyardCli => "Dockyard",
        Component.Tray => "Dockyard tray",
        Component.Kind => Tools.Kind.Title,
        Component.Kubectl => Tools.Kubectl.Title,
        Component.Helm => Tools.Helm.Title,
        _ => c.ToString(),
    };

    [SupportedOSPlatform("windows")]
    public static async Task<SemVer?> Installed(Component c) => c switch
    {
        Component.DockyardCli => File.Exists(Paths.DockyardCliExe) ? ParseOwnVersion(System.Diagnostics.FileVersionInfo.GetVersionInfo(Paths.DockyardCliExe).ProductVersion) : null,
        Component.Engine => File.Exists(Paths.DockerdExe) ? await ExeVersions.Of(Paths.DockerdExe, async () => await Shell.Check(Paths.DockerdExe, "--version")) : null,
        Component.DockerCli => File.Exists(Paths.DockerExe) ? await ExeVersions.Of(Paths.DockerExe, async () => (await Shell.Run(Paths.DockerExe, "--version")).Output) : null,
        Component.Dashboard => File.Exists(Paths.DashboardExe) ? ParseOwnVersion(System.Diagnostics.FileVersionInfo.GetVersionInfo(Paths.DashboardExe).ProductVersion) : null,
        Component.Compose => await PluginVersion("docker-compose.exe", "version", "--short"),
        Component.Buildx => await PluginVersion("docker-buildx.exe", "version"),
        Component.Kind or Component.Kubectl or Component.Helm => await OwnToolVersion(Tools.Find(c)!),
        Component.LinuxEngine => Settings.Load().RemovedComponents.Contains(ComponentIds.Name(Component.LinuxEngine)) ? null : await new WslDistro(ProcessRunner.Instance).DockerVersion(),
        // Setup runs from a download and can be newer than what is installed, so not this process's own version.
        Component.Tray => File.Exists(Paths.AppExe) ? ParseOwnVersion(System.Diagnostics.FileVersionInfo.GetVersionInfo(Paths.AppExe).ProductVersion) : null,
        _ => null,
    };

    public static async Task<Release?> Latest(ComponentReleases releases, Component c) => c switch
    {
        Component.DockyardCli => await releases.LatestComponentAsset(CliComponent, CliAssetPattern),
        Component.Engine or Component.DockerCli => WindowsDocker,
        Component.Dashboard => await releases.LatestComponentAsset(DashboardComponent, DashboardZipPattern),
        Component.Compose => WindowsCompose,
        Component.Buildx => WindowsBuildx,
        Component.LinuxEngine => LinuxDocker,
        Component.Tray => await releases.LatestComponentAsset(TrayComponent, TrayZipPattern),
        Component.Kind or Component.Kubectl or Component.Helm => Tools.Pinned(Tools.Find(c)!),
        _ => null,
    };

    public static Release WindowsDocker => Pinned.Docker("win", "x86_64", "zip");
    public static Release WindowsCompose => Pinned.Compose("docker-compose-windows-x86_64.exe");
    public static Release WindowsBuildx => Pinned.Buildx("windows-amd64.exe");
    public static Release LinuxDocker => Pinned.Docker("linux", "x86_64", "tgz");
    public static Release LinuxCompose => Pinned.Compose("docker-compose-linux-x86_64");
    public static Release LinuxBuildx => Pinned.Buildx("linux-amd64");

    public static bool IsRateLimited(HttpRequestException e) => IsRateLimit(e.StatusCode);

    static bool IsRateLimit(HttpStatusCode? status) => status is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests;

    internal static void EnsureSuccess(HttpResponseMessage response, string url)
    {
        if (response.IsSuccessStatusCode) return;
        var host = new Uri(url).Host;
        var code = (int)response.StatusCode;
        var message = IsRateLimit(response.StatusCode)
            ? $"{host} is refusing or limiting requests from this network right now ({code}). Try again later."
            : $"Could not get {url}: {host} answered {code} ({response.StatusCode}).";
        throw new HttpRequestException(message, null, response.StatusCode);
    }

    // Releases are read from github.com and not api.github.com: the API allows 60 anonymous calls an hour per address,
    // which everyone behind one office network or VPN shares.
    internal static string AssetUrl(string repo, string tag, string asset) => $"https://github.com/{repo}/releases/download/{tag}/{asset}";

    // The running app's own component is what its setup puts in place, so it goes by its own version; any other by what is
    // installed. A development build (0.0.0) has no release of its own.
    internal static SemVer? VersionOf(string component, SemVer? installed, RunningApp app, string ownVersion) =>
        ThisApp.OwnComponent(app) == component && ParseOwnVersion(ownVersion) is { } own && own != Development ? own : installed;

    internal static readonly SemVer Development = new(0, 0, 0);

    [SupportedOSPlatform("windows")]
    static async Task<SemVer?> OwnToolVersion(CliTool tool) =>
        File.Exists(Paths.ToolExe(tool)) ? await ExeVersions.Of(Paths.ToolExe(tool), async () => (await Shell.Run(Paths.ToolExe(tool), tool.VersionArgs)).Output) : null;

    static async Task<SemVer?> PluginVersion(string exe, params string[] args)
    {
        var path = Path.Combine(Paths.PluginDir, exe);
        return File.Exists(path) ? await ExeVersions.Of(path, async () => (await Shell.Run(path, args)).Output) : null;
    }

    // Components are released on their own, tagged <component>/<version>; components.json on the release tagged index
    // names each one's latest. See docs/decisions.md, "Components release on their own".
    public const string DashboardZipPattern = @"^Dockyard\.Dashboard\.zip$";
    public const string CliAssetPattern = @"^dockyard-windows-x64\.exe$";
    public const string TrayComponent = "tray";
    public const string DashboardComponent = "dashboard";
    public const string CliComponent = "cli";
    public const string EngineComponent = "engine";
    public const string VmAsset = @"^dockyard-vm-[\d.]+-aarch64\.tar\.gz$";

    public static string ComponentTag(string component, string version) => $"{component}/v{version}";

    internal sealed record ComponentEntry(string Tag, SemVer Version, IReadOnlyDictionary<string, SemVer> Requires);

    // Each component's entry is its newest stable release; "prerelease" in it, when there is one newer than that, its newest
    // prerelease. Of the two, the newer one that is allowed is the latest.
    internal static Dictionary<string, ComponentEntry> ParseIndex(string json, bool includePrereleases = false)
    {
        var entries = new Dictionary<string, ComponentEntry>();
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                if (p.Value.ValueKind != System.Text.Json.JsonValueKind.Object) continue;
                ComponentEntry?[] candidates =
                [
                    Entry(p.Value),
                    p.Value.TryGetProperty("prerelease", out var pre) && pre.ValueKind == System.Text.Json.JsonValueKind.Object ? Entry(pre) : null,
                ];
                if (candidates.OfType<ComponentEntry>().Where(c => includePrereleases || !c.Version.IsPrerelease).MaxBy(c => c.Version) is { } latest)
                    entries[p.Name] = latest;
            }
        }
        catch (System.Text.Json.JsonException) { }
        return entries;
    }

    static ComponentEntry? Entry(System.Text.Json.JsonElement e)
    {
        var tag = e.TryGetProperty("tag", out var t) ? t.GetString() : null;
        var version = ParseOwnVersion(e.TryGetProperty("version", out var v) ? v.GetString() : null);
        if (tag is null || version is null) return null;
        var requires = new Dictionary<string, SemVer>();
        if (e.TryGetProperty("requires", out var r) && r.ValueKind == System.Text.Json.JsonValueKind.Object)
            foreach (var q in r.EnumerateObject())
                if (ParseOwnVersion(q.Value.GetString()) is { } min) requires[q.Name] = min;
        return new ComponentEntry(tag, version, requires);
    }

    // An update waits until every component it names is at least that version: that component's own update comes first.
    // One that is not there, or a development build (0.0.0), stands in the way of nothing.
    internal static bool RequirementsMet(ComponentEntry entry, Func<string, SemVer?> versionOf) =>
        entry.Requires.All(r => versionOf(r.Key) is not { } version || version == Development || version >= r.Value);

    internal static string? ReleaseTag(string component, SemVer? version, string? tag) =>
        tag ?? (version is null || version == Development ? null : ComponentTag(component, version.ToString()));

    // A dropped connection on a large file should not fail a whole install; what is not found stays an error at once.
    public static async Task DownloadFile(string url, string target, HttpClient? client = null)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var response = await (client ?? Http).GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
                EnsureSuccess(response, url);
                await using var content = await response.Content.ReadAsStreamAsync();
                await WriteReplacing(content, target);
                return;
            }
            catch (Exception e) when (attempt < 3 && e is IOException or HttpRequestException { StatusCode: null })
            {
                await Task.Delay(TimeSpan.FromSeconds(2 * attempt));
            }
        }
    }

    // Renamed into place: writing to the target directly would follow a symlink and overwrite what it points at,
    // such as the plugin inside another Docker app's bundle.
    internal static async Task WriteReplacing(Stream content, string target)
    {
        var partial = target + ".download";
        try
        {
            await using (var file = File.Create(partial)) await content.CopyToAsync(file);
            File.Move(partial, target, overwrite: true);
        }
        finally
        {
            File.Delete(partial);
        }
    }

    // major.minor.patch only: a package's -1~ubuntu or another tool's -rc is no prerelease to order by.
    public static SemVer? ParseVersion(string? text) => SemVer.Find(text) is { } v ? new SemVer(v.Major, v.Minor, v.Patch) : null;

    // With the prerelease, for Dockyard's own components, whose releases can be one.
    public static SemVer? ParseOwnVersion(string? text) => SemVer.Find(text);
}
