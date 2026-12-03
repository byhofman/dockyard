using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class ClusterCreateCommand : AsyncCommand<CreateSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, CreateSettings s, CancellationToken cancellation)
    {
        await new Clusters(Console.WriteLine).Create(s.Name, Request(s));
        return 0;
    }

    internal static ClusterRequest Request(CreateSettings s) => new()
    {
        Workers = s.Workers,
        Addons = Clusters.Addons(s.Addons),
        Storage = Clusters.Storage(s.Storage),
        LoadBalancer = !s.NoLoadBalancer,
        Ports = Clusters.Ports(s.Ports),
        Definition = Files.Read(s.File),
        Kubernetes = s.Kubernetes,
    };
}
