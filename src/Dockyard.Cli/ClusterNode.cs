namespace Dockyard.Cli;

sealed record ClusterNode(string Name, string Role, string State, string Image)
{
    // docker ps lines of State, Image, Names and the kind role label, tab separated.
    public static IReadOnlyList<ClusterNode> Parse(string lines) => lines.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(l => l.Split('\t'))
        .Select(p => new ClusterNode(p.ElementAtOrDefault(2) ?? "", p.ElementAtOrDefault(3) is { Length: > 0 } role ? role : "-", p[0], p.ElementAtOrDefault(1) ?? ""))
        .OrderBy(n => n.Role != "control-plane").ThenBy(n => n.Name).ToList();
}
