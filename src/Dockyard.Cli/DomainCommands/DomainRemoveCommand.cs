using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class DomainRemoveCommand(CliEnvironment env) : AsyncCommand<DomainSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, DomainSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        await setup.RemoveDomain(s.Domain, new ProgressRenderer(env.Console, env.Error));
        return 0;
    }
}
