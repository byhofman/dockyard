using System.Text.Json;
using System.Text.Json.Nodes;

namespace Dockyard.Core;

// Which components have an update, as the last check by any of Dockyard's apps found and the last update left it, beside
// the settings: the tray shows it without checking itself, also after the dashboard or the CLI updated something.
static class UpdateState
{
    const string FileName = "updates.json";

    // null when no check wrote one yet.
    public static IReadOnlySet<string>? Read(string folder)
    {
        try
        {
            var file = Path.Combine(folder, FileName);
            if (!File.Exists(file)) return null;
            return JsonNode.Parse(File.ReadAllText(file)) is JsonArray ids
                ? ids.Select(i => i?.GetValue<string>()).OfType<string>().ToHashSet()
                : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { return null; }
    }

    public static void Checked(string folder, IEnumerable<(string Id, bool HasUpdate)> checks)
    {
        var ids = Read(folder)?.ToHashSet() ?? [];
        foreach (var (id, hasUpdate) in checks)
            if (hasUpdate) ids.Add(id);
            else ids.Remove(id);
        Write(folder, ids);
    }

    public static void Updated(string folder, IEnumerable<string> done)
    {
        if (Read(folder) is not { } known) return;
        Write(folder, known.Except(done));
    }

    static void Write(string folder, IEnumerable<string> ids)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, FileName);
            var temp = file + $".{Environment.ProcessId}.tmp";
            File.WriteAllText(temp, new JsonArray([.. ids.Order(StringComparer.Ordinal).Select(i => (JsonNode)i)]).ToJsonString());
            File.Move(temp, file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
