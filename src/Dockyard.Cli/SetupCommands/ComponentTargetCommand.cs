using Spectre.Console;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class ComponentTargetCommand(CliEnvironment env) : AsyncCommand<ComponentTargetSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, ComponentTargetSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        if (s.Version is null) env.Console.WriteLine(setup.TargetVersion(s.Flag) ?? "latest");
        else
        {
            var follows = s.Version.Equals("latest", StringComparison.OrdinalIgnoreCase);
            var warnings = follows ? [] : await setup.VersionWarnings(s.Flag, s.Version);
            await setup.SetTargetVersion(s.Flag, s.Version);
            foreach (var warning in warnings) env.Error.WriteLine($"Warning: {warning}");
            env.Console.WriteLine($"{s.Flag} is {(setup.TargetVersion(s.Flag) is { } held ? $"held at {held}; dockyard update {s.Flag} moves it there" : "back to following the newest")}");
        }
        return 0;
    }
}
