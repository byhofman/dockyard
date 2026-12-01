namespace Dockyard.Core;

// An update that replaces the dockyard command or the dashboard brings that copy's engine part (the WSL guest bundle on
// Windows, the agent on Linux), which the process that did the update does not carry. So the new copy applies its own,
// started with Mode, and the engine gets EngineRestartRule's restart for it.
static class GuestStep
{
    public const string Mode = "--guest-step";

    public static bool IsWorker(IReadOnlyList<string> args) => args is [Mode];

    // The updated copies that carry an engine part, in the order they were updated.
    public static IReadOnlyList<string> Copies(IEnumerable<Component> updated, string cliExe, string? dashboardExe, Func<string, bool> exists)
    {
        var done = updated.ToHashSet();
        return [.. new[] { (Component.DockyardCli, (string?)cliExe), (Component.Dashboard, dashboardExe) }
            .Where(c => done.Contains(c.Item1) && c.Item2 is not null && exists(c.Item2))
            .Select(c => c.Item2!)];
    }

    // The apps were replaced whatever happens here, so a failure is said and the update stands; setup applies it again.
    public static async Task Run(ICommandRunner runner, IEnumerable<string> copies, Action<string> log)
    {
        foreach (var exe in copies)
        {
            var r = await runner.Run(exe, Mode);
            foreach (var line in r.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) log(line);
            if (r.ExitCode != 0)
                log($"The engine keeps Dockyard's previous part ({(r.Error.Trim() is { Length: > 0 } why ? why : $"{Path.GetFileName(exe)} exited with {r.ExitCode}")}); dockyard setup puts the new one in place");
        }
    }
}
