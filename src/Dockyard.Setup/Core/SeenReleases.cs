using System.Text.Json;
using System.Text.Json.Nodes;

namespace Dockyard.Core;

// The day this computer first saw each release offered, beside the settings: the cooldown counts from it, for every source
// alike, since winget, Homebrew and apt give no release date.
static class SeenReleases
{
    const string FileName = "seen-releases.json";

    // When the release can be offered, null when it can be now. Remembers it the first time it is asked about.
    public static DateTime? ReadyOn(string folder, string component, SemVer version, int cooldownDays, DateTime now)
    {
        if (cooldownDays <= 0) return null;
        var key = $"{component}@{version}";
        var seen = Read(folder);
        if (!seen.TryGetValue(key, out var first))
        {
            first = now;
            seen[key] = first;
            Write(folder, seen);
        }
        var ready = first.AddDays(cooldownDays);
        return ready > now ? ready : null;
    }

    static Dictionary<string, DateTime> Read(string folder)
    {
        try
        {
            var file = Path.Combine(folder, FileName);
            if (!File.Exists(file) || JsonNode.Parse(File.ReadAllText(file)) is not JsonObject o) return [];
            var seen = new Dictionary<string, DateTime>();
            foreach (var (key, value) in o)
                if (DateTime.TryParse(value?.GetValue<string>(), null, System.Globalization.DateTimeStyles.RoundtripKind, out var at)) seen[key] = at.ToUniversalTime();
            return seen;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { return []; }
    }

    static void Write(string folder, Dictionary<string, DateTime> seen)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, FileName);
            var temp = file + $".{Environment.ProcessId}.tmp";
            var o = new JsonObject();
            foreach (var (key, at) in seen.OrderBy(p => p.Key, StringComparer.Ordinal)) o[key] = at.ToString("O");
            File.WriteAllText(temp, o.ToJsonString());
            File.Move(temp, file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
