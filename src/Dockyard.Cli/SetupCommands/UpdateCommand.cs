using Dockyard.Setup;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class UpdateCommand(CliEnvironment env) : AsyncCommand<UpdateSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, UpdateSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        if (s.Components.Length > 0 && !s.Check)
        {
            await setup.Update(Names.Split(s.Components), new ProgressRenderer(env.Console, env.Error));
            return 0;
        }
        var checks = await setup.CheckUpdates(s.Components.Length > 0 ? Names.Split(s.Components) : null, cancellation);
        var list = new CliList("NAME", "COMPONENT", "INSTALLED", "NEWEST", "SOURCE", "STATUS");
        foreach (var check in checks)
        {
            if (check.Error is { } problem) { env.Error.WriteLine($"{check.Row.Title}: {problem}"); continue; }
            if (s.Quiet && !check.Row.CanUpdate) continue;
            list.Add(check.Row.Name, [check.Row.Name, check.Row.Title, check.Row.Installed ?? "not installed", check.Row.Newest, check.Row.Source, Status(check.Row)], ComponentListCommand.Json(check.Row));
        }
        list.Write(env.Console, s);
        var updatable = checks.Where(c => c.Error is null && c.Row.CanUpdate).Select(c => c.Row.Name).ToList();
        if (s.Check && !s.Json && !s.Quiet && updatable.Count > 0) env.Error.WriteLine($"dockyard update {string.Join(" ", updatable)} brings {(updatable.Count == 1 ? "it" : "them")} up to date");
        if (!s.Check) await setup.UpdateAvailable(checks, new ProgressRenderer(env.Console, env.Error));
        return checks.Any(c => c.Error is not null) ? DockyardSetup.Failed : DockyardSetup.Ok;
    }

    internal static string Status(ComponentRow row) =>
        row.Installed is null ? "-" : row.CanUpdate ? row.Target == row.Newest ? "moves to the chosen version" : "update available" : row.HeldBack is { } broken ? $"waits: {broken}" : row.WaitsUntil is { } ready ? $"offered {ready.ToLocalTime():yyyy-MM-dd}" : row.Newest is null ? "no release found" : row.Target == row.Newest ? "at the chosen version" : "up to date";
}
