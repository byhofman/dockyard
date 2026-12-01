using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class ComponentRemoveCommand(CliEnvironment env) : AsyncCommand<ComponentRemoveSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, ComponentRemoveSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        await setup.Remove(s.Flag, s.RemoveData, new ProgressRenderer(env.Console, env.Error));
        return 0;
    }
}
