using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class ClusterUseCommand : AsyncCommand<NameSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, NameSettings s, CancellationToken cancellation)
    {
        await new Clusters(Console.WriteLine).Use(s.Name);
        return 0;
    }
}
