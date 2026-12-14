using Spectre.Console;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class ComponentTargetCommand(CliEnvironment env) : AsyncCommand<ComponentTargetSettings>
{
    public override Task<int> ExecuteAsync(CommandContext context, ComponentTargetSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        if (s.Version is null) env.Console.WriteLine(setup.TargetVersion(s.Flag) ?? "latest");
        else
        {
            setup.SetTargetVersion(s.Flag, s.Version);
            env.Console.WriteLine($"{s.Flag} is {(setup.TargetVersion(s.Flag) is { } held ? $"held at {held}; dockyard update {s.Flag} moves it there" : "back to following the newest")}");
        }
        return Task.FromResult(0);
    }
}
