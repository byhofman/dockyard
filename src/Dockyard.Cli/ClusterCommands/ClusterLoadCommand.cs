using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class ClusterLoadCommand : AsyncCommand<LoadSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, LoadSettings s, CancellationToken cancellation)
    {
        await new Clusters(Console.WriteLine).Load(s.Name, s.Images);
        return 0;
    }
}
