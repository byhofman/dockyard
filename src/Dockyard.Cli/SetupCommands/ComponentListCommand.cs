using System.Text.Json.Nodes;
using Dockyard.Setup;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class ComponentListCommand(CliEnvironment env) : AsyncCommand<ListSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, ListSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        var list = new CliList("NAME", "COMPONENT", "INSTALLED", "NEWEST", "SOURCE", "USED BY", "NOTE");
        foreach (var row in await setup.ComponentsAsync(cancellation))
            list.Add(row.Name, [row.Name, row.Title, row.Installed ?? "not installed", row.Newest, row.Source, string.Join(", ", row.UsedBy), Note(row)], Json(row));
        list.Write(env.Console, s);
        return 0;
    }

    // As the dashboard's Updates & components says it: why a component has to stay, or what it needs.
    internal static string? Note(ComponentRow row)
    {
        var note = row.RequiredBecause is { Length: > 0 } why ? $"Required: {why}" : row.Needs;
        if (row.HeldBack is { } broken) note = $"{row.Newest} waits: {broken} {note}".TrimEnd();
        return row.Target is { } held ? $"Held at {held}. {note}".TrimEnd() : note;
    }

    internal static JsonObject Json(ComponentRow row) => new()
    {
        ["name"] = row.Name,
        ["title"] = row.Title,
        ["group"] = row.Group,
        ["installed"] = row.Installed,
        ["newest"] = row.Newest,
        ["updateAvailable"] = row.CanUpdate,
        ["target"] = row.Target,
        ["heldBack"] = row.HeldBack,
        ["previous"] = row.Previous,
        ["uses"] = CliList.Strings(row.Uses),
        ["usedBy"] = CliList.Strings(row.UsedBy),
        ["source"] = row.Source,
        ["requiredBecause"] = row.RequiredBecause,
        ["note"] = row.Needs,
        ["canAdd"] = row.CanAdd,
        ["canRemove"] = row.CanRemove,
        ["keepsData"] = row.HasData,
    };
}
