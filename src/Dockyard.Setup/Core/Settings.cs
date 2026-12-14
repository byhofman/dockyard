using System.Text.Json;
using System.Text.Json.Nodes;

namespace Dockyard.Core;

sealed class Settings
{
    public bool StopOtherOnSwitch { get; set; } = true;
    public bool StartActiveAtLogon { get; set; } = true;
    // Components removed on purpose, so that rerunning setup or updating does not bring them back.
    public List<string> RemovedComponents { get; set; } = [];
    public bool HttpsEnabled { get; set; }
    // Names under dockyard.internal, the proxy and the names clusters publish; off leaves containers' DNS as it is.
    public bool ContainerDomains { get; set; } = true;
    // Tools from winget, Homebrew or apt/dnf where there is one; otherwise Dockyard's own pinned downloads.
    public ToolSource Source { get; set; } = ToolSource.PackageManager;
    // k, completion, $do and $now in the shell's profile.
    public bool KubectlShell { get; set; }
    // dockctx in the shell's profile while the dockyard command is installed.
    public bool Dockctx { get; set; } = true;
    // The shells that get those blocks, by ShellSetup's ids; null until the user chooses.
    public List<string>? Shells { get; set; }
    // Updates offer Dockyard's own prereleases too, when they are newer than its newest release.
    public bool IncludePrereleases { get; set; }
    // The resource saver, read by dockyard-host by these names (IdleSettings); 0 is never.
    public int FreeMemoryAfterMinutes { get; set; } = Dockyard.Shared.IdleSettings.DefaultFreeMinutes;
    public int StopEngineAfterMinutes { get; set; } = Dockyard.Shared.IdleSettings.DefaultStopMinutes;
    // Days a release is known before updates offer it; 0 offers it at once. Releases carry no date of their own across winget,
    // Homebrew and apt, so it counts from the day this computer first saw it (SeenReleases).
    public int UpdateCooldownDays { get; set; }
    // Versions components are held at, by component name: an update moves a component there and leaves it when it is there.
    public Dictionary<string, string> TargetVersions { get; set; } = [];
    // Domains of the user's own that clusters publish to and Dockyard answers for, each with a root CA of its own.
    public List<string> DeclaredDomains { get; set; } = [];

    string file = Paths.SettingsFile;
    internal string Folder => Path.GetDirectoryName(file)!;
    JsonObject loaded = [];

    public static Settings Load() => Load(Paths.SettingsFile);

    public static Settings Load(string file)
    {
        Settings settings;
        try { settings = JsonSerializer.Deserialize(File.ReadAllText(file), SettingsJson.Default.Settings) ?? new(); }
        // None yet, or one this version cannot read: the defaults, which the next save writes.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { settings = new(); }
        settings.file = file;
        settings.loaded = settings.AsJson();
        return settings;
    }

    // Writes only what changed since this copy was loaded, over what is on disk now: the dashboard, a setup run and the
    // tray each hold a copy, and a whole stale copy would undo what another one saved meanwhile.
    public void Save()
    {
        var mine = AsJson();
        // Nothing to say when nothing changed: setup runs this every time, also for a user who may not write here.
        if (mine.All(p => JsonNode.DeepEquals(p.Value, loaded[p.Key]))) return;
        var merged = Load(file).AsJson();
        foreach (var (name, value) in mine)
            if (!JsonNode.DeepEquals(value, loaded[name])) merged[name] = value?.DeepClone();
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, merged.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        Reload();
    }

    // What is on disk now, without what this copy holds unsaved.
    public Settings OnDisk() => Load(file);

    // What is on disk now, which another process may have changed.
    public void Reload()
    {
        var current = Load(file);
        // The serializer's own list, so Reload copies exactly what Save compares.
        foreach (var property in SettingsJson.Default.Settings.Properties)
            (property.Set ?? throw new InvalidOperationException($"settings.json's {property.Name} cannot be read back"))(this, property.Get!(current));
        loaded = current.loaded;
    }

    JsonObject AsJson() => JsonSerializer.SerializeToNode(this, SettingsJson.Default.Settings)!.AsObject();
}
