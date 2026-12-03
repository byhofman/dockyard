using Dockyard.Kind;

namespace Dockyard.Cli;

// One row of dockyard cluster ls. The node containers say whether it runs and, for a cluster made elsewhere, its version.
sealed record ClusterLine(string Name, string Kubernetes, string Nodes, string Details)
{
    public static ClusterLine From(string name, string? kubernetes, string? details, string nodeStates)
    {
        var nodes = nodeStates.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(l => l.Split('\t')).ToList();
        var running = nodes.Count(n => n[0] == "running");
        var version = kubernetes ?? nodes.Select(n => n.Length > 1 ? KindImages.VersionOf(n[1]) : null).FirstOrDefault(v => v is not null);
        var state = nodes.Count == 0 ? "no nodes" : running == nodes.Count ? $"{running} running" : $"{running} of {nodes.Count} running";
        return new(name, version ?? "-", state, details ?? "made elsewhere");
    }
}
