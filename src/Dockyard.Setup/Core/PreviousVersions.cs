using System.Text.Json;
using System.Text.Json.Nodes;

namespace Dockyard.Core;

// The version each component had before the last update Dockyard did of it, beside the settings. Going back to it is the
// same as choosing it, so the version is all that is kept.
static class PreviousVersions
{
    const string FileName = "previous-versions.json";

    public static IReadOnlyDictionary<Component, SemVer> Read(string folder)
    {
        Dictionary<Component, SemVer> versions = [];
        try
        {
            var file = Path.Combine(folder, FileName);
            if (!File.Exists(file) || JsonNode.Parse(File.ReadAllText(file)) is not JsonObject o) return versions;
            foreach (var (key, value) in o)
                if (Enum.TryParse<Component>(key, out var id) && TargetVersions.Exact(value?.GetValue<string>() ?? "") is { } version) versions[id] = version;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { }
        return versions;
    }

    public static void Moved(string folder, IEnumerable<(Component Component, SemVer From)> moves)
    {
        var versions = Read(folder).ToDictionary(v => ComponentIds.Name(v.Key), v => v.Value);
        foreach (var (component, from) in moves) versions[ComponentIds.Name(component)] = from;
        if (versions.Count == 0) return;
        try
        {
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, FileName);
            var temp = file + $".{Environment.ProcessId}.tmp";
            var o = new JsonObject();
            foreach (var (key, version) in versions.OrderBy(v => v.Key, StringComparer.Ordinal)) o[key] = version.ToString();
            File.WriteAllText(temp, o.ToJsonString());
            File.Move(temp, file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
