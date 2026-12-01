using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class ClusterKubeconfigCommand : AsyncCommand<NameSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, NameSettings s, CancellationToken cancellation)
    {
        await new Clusters(Console.WriteLine).Kubeconfig(s.Name);
        return 0;
    }
}
