using System.Text.Json;
using System.Text.Json.Nodes;
using Spectre.Console;

namespace Dockyard.Cli;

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
