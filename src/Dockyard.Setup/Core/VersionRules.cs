using Dockyard.Kind;

namespace Dockyard.Core;

// Which versions work together. Only what a publisher states is a rule here; the Docker tools have none, since each of them
// speaks the API of every engine Dockyard can find.
static class VersionRules
{
    // Two versions of a different major version are further apart than any number of minor ones.
    const int MajorApart = 1000;
    const int KubectlMinorsApart = 1;

    public static readonly IReadOnlyList<Component> Apps = [Component.DockyardCli, Component.Dashboard, Component.Tray];
    // What Dockyard releases itself, each of which can ask for a version of another.
    public static readonly IReadOnlyList<Component> Parts = [.. Apps, Component.DockyardEngine];
    public static readonly IReadOnlyList<Component> Components = [.. Parts, Component.Kubectl, Component.Kind];

    public static IReadOnlyList<RuleBreak> Breaks(VersionFacts facts) =>
        [.. Kubectl(facts), .. NodeImages(facts), .. SameMinor(facts), .. Needs(facts)];

    // What the second state breaks that the first did not, or not as badly.
    public static IReadOnlyList<RuleBreak> New(VersionFacts before, VersionFacts after)
    {
        var known = Breaks(before);
        return Breaks(after).Where(b => !known.Any(k => k.Key == b.Key && k.Distance >= b.Distance)).ToList();
    }

    static int Apart(SemVer a, SemVer b) => a.Major == b.Major ? Math.Abs(a.Minor - b.Minor) : MajorApart;

    static IEnumerable<RuleBreak> Kubectl(VersionFacts facts) =>
        facts.Installed.TryGetValue(Component.Kubectl, out var kubectl)
            ? facts.Clusters.Where(c => Apart(kubectl, c.Kubernetes) > KubectlMinorsApart).Select(c => new RuleBreak($"kubectl {c.Cluster}",
                $"kubectl {kubectl} and cluster {c.Cluster}, on Kubernetes {c.Kubernetes}, are more than one minor version apart, which Kubernetes does not support",
                [Component.Kubectl], [], Apart(kubectl, c.Kubernetes)))
            : [];

    // Which node images a kind was released with is only known of the one Dockyard is released with.
    static IEnumerable<RuleBreak> NodeImages(VersionFacts facts) =>
        facts.Installed.TryGetValue(Component.Kind, out var kind) && kind.ToString() == KindImages.KindVersion
            ? facts.Clusters.Where(c => KindImages.For($"v{c.Kubernetes}") is null).Select(c => new RuleBreak($"kind {c.Cluster}",
                $"kind {kind} brings no Kubernetes {c.Kubernetes}, so cluster {c.Cluster} could not be made again on it; upgrade the cluster first",
                [Component.Kind], []))
            : [];

    static IEnumerable<RuleBreak> SameMinor(VersionFacts facts)
    {
        var apps = Apps.Where(a => facts.Installed.TryGetValue(a, out var v) && v != ComponentIndex.Development).ToList();
        var versions = apps.Select(a => facts.Installed[a]).ToList();
        if (versions.Count < 2 || Apart(versions.Min()!, versions.Max()!) is var apart && apart == 0) yield break;
        yield return new RuleBreak("apps", $"{List(apps.Select(a => $"{facts.Title(a)} {facts.Installed[a]}"))} have to be of the same minor version", apps, [], apart);
    }

    static IEnumerable<RuleBreak> Needs(VersionFacts facts) =>
        from installed in facts.Installed
        where facts.Needs.ContainsKey((installed.Key, installed.Value))
        from need in facts.Needs[(installed.Key, installed.Value)]
        where facts.Installed.TryGetValue(need.Key, out var there) && there != ComponentIndex.Development && there < need.Value
        select new RuleBreak($"{installed.Key} needs {need.Key}", $"{facts.Title(installed.Key)} {installed.Value} needs {facts.Title(need.Key)} {need.Value} or newer, and {facts.Installed[need.Key]} is there",
            [installed.Key], [need.Key]);

    internal static string List(IEnumerable<string> names) => names.ToList() switch
    {
        [] => "",
        [var one] => one,
        [.. var first, var last] => $"{string.Join(", ", first)} and {last}",
    };
}
