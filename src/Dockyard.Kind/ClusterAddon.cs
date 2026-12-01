namespace Dockyard.Kind;

// A Helm chart the dashboard can put in a new cluster, at a pinned version like everything else Dockyard installs.
// Purpose is what it is for in the cluster named, and Requires the releases it does not work without.
sealed record ClusterAddon(string Title, string Release, string Chart, string Repo, string Version, string Namespace, IReadOnlyList<string> Values)
{
    public Func<string, string> Purpose { get; init; } = _ => "";
    public string Aside { get; init; } = "";
    public IReadOnlyList<string> Requires { get; init; } = [];

    // The choice as a person reads it, in the dashboard's dialogs.
    public string Choice(string cluster) => $"{Purpose(cluster)}: {Title} {Version}{Aside}";
}
