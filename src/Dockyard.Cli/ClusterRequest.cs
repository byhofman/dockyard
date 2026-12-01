using Dockyard.Kind;

namespace Dockyard.Cli;

// What dockyard cluster create was asked for, each part by name. Definition is the kind config given with --file; without
// one, it is made from Workers and Storage.
sealed record ClusterRequest
{
    public required int Workers { get; init; }
    public required IReadOnlyList<ClusterAddon> Addons { get; init; }
    public required ClusterStorage Storage { get; init; }
    public required bool LoadBalancer { get; init; }
    public required IReadOnlyList<int> Ports { get; init; }
    public string? Definition { get; init; }
    public string? Kubernetes { get; init; }
}
