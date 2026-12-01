using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class ClusterRecreateCommand : AsyncCommand<RecreateSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, RecreateSettings s, CancellationToken cancellation)
    {
        await new Clusters(Console.WriteLine).Recreate(s.Name, Files.Read(s.File));
        return 0;
    }
}
