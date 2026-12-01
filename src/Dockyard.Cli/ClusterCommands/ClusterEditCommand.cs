using Dockyard.Kind;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class ClusterEditCommand : AsyncCommand<EditSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, EditSettings s, CancellationToken cancellation)
    {
        var addons = s.Addons is null ? null : Clusters.Addons(s.Addons == "none" ? "" : s.Addons);
        var storage = s.Storage is null ? (ClusterStorage?)null : Clusters.Storage(s.Storage);
        await new Clusters(Console.WriteLine).Edit(s.Name, addons, storage);
        return 0;
    }
}
