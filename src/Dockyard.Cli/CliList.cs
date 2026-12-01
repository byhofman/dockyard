using System.Text.Json;
using System.Text.Json.Nodes;
using Spectre.Console;

namespace Dockyard.Cli;

// A list as a table, as JSON with a value of its own type per field, or as its names alone.
sealed class CliList(params string[] headers)
{
    readonly CliTable table = new(headers);
    readonly List<string> names = [];
    readonly JsonArray items = [];

    public void Add(string name, string?[] cells, JsonObject item)
    {
        names.Add(name);
        table.Add(cells);
        items.Add(item);
    }

    public bool IsEmpty => names.Count == 0;

    public void Write(IAnsiConsole console, ListSettings settings)
    {
        var writer = console.Profile.Out.Writer;
        if (settings.Json) writer.WriteLine(items.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        else if (settings.Quiet) foreach (var name in names) writer.WriteLine(name);
        else
        {
            table.Write(console);
            return;
        }
        writer.Flush();
    }

    public static JsonArray Strings(IEnumerable<string> values) => [.. values.Select(v => (JsonNode?)JsonValue.Create(v))];
}
