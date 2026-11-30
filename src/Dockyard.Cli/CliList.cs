using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

class ListSettings : CommandSettings
{
    [CommandOption("--format <format>")]
    [Description("table, or json for scripts")]
    public string Format { get; init; } = "table";

    [CommandOption("-q|--quiet")]
    [Description("Only the names, one per line")]
    public bool Quiet { get; init; }

    public bool Json => Format == "json";

    public override ValidationResult Validate() =>
        Format is not ("table" or "json") ? ValidationResult.Error("--format is table or json")
        : Quiet && Json ? ValidationResult.Error("--quiet and --format json do not go together")
        : ValidationResult.Success();
}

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

class DescribeSettings : CommandSettings
{
    [CommandOption("--format <format>")]
    [Description("text, or json for scripts")]
    public string Format { get; init; } = "text";

    public bool Json => Format == "json";

    public override ValidationResult Validate() =>
        Format is "text" or "json" ? ValidationResult.Success() : ValidationResult.Error("--format is text or json");
}

// One thing with all there is to say about it: a label per line, or a JSON object.
sealed class CliDetails
{
    readonly List<(string Label, string Text)> lines = [];
    readonly JsonObject json = [];

    public CliDetails Add(string label, string key, string? value) => Add(label, key, value, value);
    public CliDetails Add(string label, string key, bool value) => Add(label, key, value, value ? "yes" : "no");
    public CliDetails Add(string label, string key, int value) => Add(label, key, value, value.ToString());

    public CliDetails Add(string label, string key, IReadOnlyList<string> values) =>
        Add(label, key, CliList.Strings(values), values.Count == 0 ? null : string.Join(", ", values));

    public CliDetails Add(string label, string key, JsonNode? value, string? text)
    {
        json[key] = value;
        lines.Add((label, string.IsNullOrWhiteSpace(text) ? "-" : text));
        return this;
    }

    public CliDetails AddJson(string key, JsonNode? value)
    {
        json[key] = value;
        return this;
    }

    // A line for people only, such as one of a list that the JSON has as an array already.
    public CliDetails AddText(string label, string text)
    {
        lines.Add((label, text));
        return this;
    }

    public void Write(IAnsiConsole console, DescribeSettings settings)
    {
        var writer = console.Profile.Out.Writer;
        if (settings.Json) writer.WriteLine(json.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        else
        {
            var indent = lines.Max(l => l.Label.Length) + 3;
            int? room = System.Console.IsOutputRedirected ? null : Math.Max(console.Profile.Width - indent, 30);
            foreach (var (label, text) in lines)
            {
                var wrapped = CliTable.Wrap(text, room);
                writer.WriteLine($"{label}:".PadRight(indent) + wrapped[0]);
                foreach (var more in wrapped.Skip(1)) writer.WriteLine(new string(' ', indent) + more);
            }
        }
        writer.Flush();
    }
}
