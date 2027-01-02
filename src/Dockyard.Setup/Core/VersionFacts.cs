namespace Dockyard.Core;

// What the version rules look at: what is installed, or would be after an update, and the clusters there are. Needs holds
// what the release at hand of a part of Dockyard asks of another part. What is not known is left out, and breaks no rule.
sealed record VersionFacts(IReadOnlyDictionary<Component, SemVer> Installed)
{
    public IReadOnlyList<ClusterVersion> Clusters { get; init; } = [];
    public IReadOnlyDictionary<(Component Component, SemVer Version), IReadOnlyDictionary<Component, SemVer>> Needs { get; init; } =
        new Dictionary<(Component, SemVer), IReadOnlyDictionary<Component, SemVer>>();
    public Func<Component, string> Title { get; init; } = ComponentIds.Name;

    public VersionFacts With(IEnumerable<KeyValuePair<Component, SemVer>> versions)
    {
        var installed = new Dictionary<Component, SemVer>(Installed);
        foreach (var (component, version) in versions) installed[component] = version;
        return this with { Installed = installed };
    }
}
