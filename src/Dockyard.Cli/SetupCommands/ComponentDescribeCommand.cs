using Dockyard.Setup;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class ComponentDescribeCommand(CliEnvironment env) : AsyncCommand<ComponentDescribeSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, ComponentDescribeSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        var rows = await setup.ComponentsAsync(cancellation);
        var row = rows.FirstOrDefault(r => string.Equals(r.Name, s.Name, StringComparison.OrdinalIgnoreCase) || string.Equals(r.Id, s.Name, StringComparison.OrdinalIgnoreCase))
            ?? throw new UsageException($"There is no {s.Name} here. Components: {string.Join(", ", rows.Select(r => r.Name))}");
        Details(row).Write(env.Console, s);
        return 0;
    }

    internal static CliDetails Details(ComponentRow row) => new CliDetails()
        .Add("Name", "name", row.Name)
        .Add("Component", "title", row.Title)
        .Add("Group", "group", row.Group)
        .Add("Installed", "installed", row.Installed, row.Installed ?? "not installed")
        .Add("Newest", "newest", row.Newest)
        .Add("Version followed", "target", row.Target, Followed(row))
        .Add("Status", "updateAvailable", row.CanUpdate, UpdateCommand.Status(row))
        .Add("Source", "source", row.Source)
        .Add("Required", "requiredBecause", row.RequiredBecause, row.RequiredBecause ?? "no")
        .Add("Update held back", "heldBack", row.HeldBack, row.HeldBack ?? "no")
        .Add("Previous version", "previous", row.Previous, row.Previous is null ? null : $"{row.Previous}; dockyard component rollback {row.Name} goes back to it")
        .Add("Does not work without", "uses", row.Uses)
        .Add("Used by", "usedBy", row.UsedBy)
        .Add("Note", "note", row.Needs)
        .Add("Can be added", "canAdd", row.CanAdd)
        .Add("Can be removed", "canRemove", row.CanRemove)
        .Add("Removing takes data along", "keepsData", row.HasData, row.HasData ? "its images and containers, with --remove-data" : "no");

    static string Followed(ComponentRow row) =>
        (row.Target is { } held ? $"held at {held}" : "the newest") + (row.NoVersionBecause is { } why ? $"; no other can be chosen: {why}" : "");
}
