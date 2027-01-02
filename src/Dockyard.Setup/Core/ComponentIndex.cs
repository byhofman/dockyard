namespace Dockyard.Core;

// Components are released on their own, tagged <component>/v<version>; components.json on the release tagged index
// names each one's latest. See docs/decisions.md, "Components release on their own".
static class ComponentIndex
{
    public const string TrayComponent = "tray";
    public const string DashboardComponent = "dashboard";
    public const string CliComponent = "cli";
    public const string EngineComponent = "engine";

    public const string TrayZipPattern = @"^Dockyard\.Tray\.zip$";
    public const string DashboardZipPattern = @"^Dockyard\.Dashboard\.zip$";
    public const string CliAssetPattern = @"^dockyard-windows-x64\.exe$";
    public const string ImageAsset = @"^dockyard-linux-[\d.]+-x86_64\.tar\.gz$";
    public const string VmAsset = @"^dockyard-vm-[\d.]+-aarch64\.tar\.gz$";
    public const string GuestAsset = @"^dockyard-guest-[\d.]+-x86_64\.tar\.gz$";

    static readonly (string Name, Component Id)[] Released =
        [(CliComponent, Component.DockyardCli), (DashboardComponent, Component.Dashboard), (TrayComponent, Component.Tray), (EngineComponent, Component.DockyardEngine)];

    public static Component? ComponentOf(string name) => Released.Where(r => r.Name == name).Select(r => (Component?)r.Id).FirstOrDefault();

    public static string ComponentTag(string component, string version) => $"{component}/v{version}";

    // Releases are read from github.com and not api.github.com: the API allows 60 anonymous calls an hour per address,
    // which everyone behind one office network or VPN shares.
    internal static string AssetUrl(string repo, string tag, string asset) => $"https://github.com/{repo}/releases/download/{tag}/{asset}";

    internal sealed record ComponentEntry(string Tag, SemVer Version, IReadOnlyDictionary<string, SemVer> Requires);

    internal static readonly SemVer Development = new(0, 0, 0);

    // The running app's own component is what its setup puts in place, so it goes by its own version; any other by what is
    // installed. A development build (0.0.0) has no release of its own.
    internal static SemVer? VersionOf(string component, SemVer? installed, RunningApp app, string ownVersion) =>
        ThisApp.OwnComponent(app) == component && SemVer.Find(ownVersion) is { } own && own != Development ? own : installed;

    // Each component's entry is its newest stable release; "prerelease" in it, when there is one newer than that, its newest
    // prerelease. Of the two, the newer one that is allowed is the latest.
    internal static Dictionary<string, ComponentEntry> Parse(string json, bool includePrereleases = false)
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
        var version = SemVer.Find(e.TryGetProperty("version", out var v) ? v.GetString() : null);
        if (tag is null || version is null) return null;
        var requires = new Dictionary<string, SemVer>();
        if (e.TryGetProperty("requires", out var r) && r.ValueKind == System.Text.Json.JsonValueKind.Object)
            foreach (var q in r.EnumerateObject())
                if (SemVer.Find(q.Value.GetString()) is { } min) requires[q.Name] = min;
        return new ComponentEntry(tag, version, requires);
    }

    // An update waits until every component it names is at least that version: that component's own update comes first.
    // One that is not there, or a development build (0.0.0), stands in the way of nothing.
    internal static bool RequirementsMet(ComponentEntry entry, Func<string, SemVer?> versionOf) =>
        entry.Requires.All(r => versionOf(r.Key) is not { } version || version == Development || version >= r.Value);

    // What this build's own release asks of the others, as scripts/update-index.sh writes it into components.json.
    internal static IReadOnlyDictionary<string, SemVer>? OwnRequirements(Component id, SemVer own)
    {
        using var stream = typeof(ComponentIndex).Assembly.GetManifestResourceStream("component-requires.json");
        if (stream is null) return null;
        using var doc = System.Text.Json.JsonDocument.Parse(stream);
        var name = Released.Where(r => r.Id == id).Select(r => r.Name).FirstOrDefault();
        if (name is null || !doc.RootElement.TryGetProperty(name, out var requires)) return null;
        Dictionary<string, SemVer> versions = [];
        foreach (var r in requires.EnumerateObject())
            if (SemVer.Find(r.Value.GetString()) is { } min) versions[r.Name] = own.ToString().StartsWith($"{min}-", StringComparison.Ordinal) ? own : min;
        return versions;
    }

    internal static string? ReleaseTag(string component, SemVer? version, string? tag) =>
        tag ?? (version is null || version == Development ? null : ComponentTag(component, version.ToString()));
}
