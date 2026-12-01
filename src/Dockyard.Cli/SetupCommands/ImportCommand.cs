using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class ImportCommand(CliEnvironment env) : AsyncCommand<ImportSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, ImportSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        await setup.Import(new ProgressRenderer(env.Console, env.Error), s.From);
        return 0;
    }
}
