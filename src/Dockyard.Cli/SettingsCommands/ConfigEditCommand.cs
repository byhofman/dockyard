using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class ConfigEditCommand(CliEnvironment env) : AsyncCommand<ConfigSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, ConfigSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        return await ConfigEdit.Run(setup, s.Engine ?? setup.ActiveEngine(), env);
    }
}
