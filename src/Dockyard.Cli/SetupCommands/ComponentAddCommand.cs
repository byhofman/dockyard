using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class ComponentAddCommand(CliEnvironment env) : AsyncCommand<ComponentNameSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, ComponentNameSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        await setup.Add(s.Flag, new ProgressRenderer(env.Console, env.Error));
        return 0;
    }
}
