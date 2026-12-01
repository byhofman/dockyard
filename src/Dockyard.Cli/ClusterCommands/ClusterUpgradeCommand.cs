using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class ClusterUpgradeCommand : AsyncCommand<UpgradeSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, UpgradeSettings s, CancellationToken cancellation)
    {
        return await new Clusters(Console.WriteLine).Upgrade(s.Name, s.Kubernetes) ? 0 : 1;
    }
}
