using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class ClusterDeleteCommand : AsyncCommand<NameSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, NameSettings s, CancellationToken cancellation)
    {
        await new Clusters(Console.WriteLine).Delete(s.Name);
        return 0;
    }
}
