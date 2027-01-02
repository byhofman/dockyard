namespace Dockyard.Core;

// What can move to a newer version without breaking a rule that holds now, looked at as one step: two parts that only fit
// together at their new versions go together, and one whose counterpart has no fitting release waits for it.
sealed record UpdatePlan(IReadOnlyDictionary<Component, SemVer> Go, IReadOnlyDictionary<Component, RuleBreak> HeldBack)
{
    // chosen: what the user holds at a version. That was their decision, so it is never held back.
    public static UpdatePlan For(VersionFacts now, IReadOnlyDictionary<Component, SemVer> wanted, IReadOnlySet<Component> chosen)
    {
        var go = new Dictionary<Component, SemVer>(wanted);
        Dictionary<Component, RuleBreak> held = [];
        while (Stops(now, go, chosen).ToList() is [var (broken, stop), ..])
            foreach (var component in stop)
            {
                go.Remove(component);
                held[component] = broken;
            }
        return new(go, held);
    }

    // What was asked for, with those of available that have to come along.
    public static IReadOnlyDictionary<Component, SemVer> Together(VersionFacts now, IReadOnlyDictionary<Component, SemVer> wanted,
        IReadOnlyDictionary<Component, SemVer> available, IReadOnlySet<Component> chosen)
    {
        var go = new Dictionary<Component, SemVer>(wanted);
        for (var added = true; added;)
        {
            added = false;
            foreach (var (broken, _) in Stops(now, go, chosen))
            {
                var more = broken.Movers.Concat(broken.Others).Where(c => !go.ContainsKey(c) && available.ContainsKey(c)).ToDictionary(c => c, c => available[c]);
                if (more.Count == 0 || VersionRules.New(now, now.With(go).With(more)).Any(b => b.Key == broken.Key)) continue;
                foreach (var (component, version) in more) go[component] = version;
                added = true;
                break;
            }
        }
        return go;
    }

    // Each rule these updates would break, with the updates that break it.
    public static IEnumerable<(RuleBreak Broken, IReadOnlyList<Component> Stop)> Stops(VersionFacts now, IReadOnlyDictionary<Component, SemVer> go, IReadOnlySet<Component> chosen)
    {
        foreach (var broken in VersionRules.New(now, now.With(go)))
        {
            var movers = broken.Movers.Where(Moves).ToList();
            var stop = movers.Count > 0 ? movers : broken.Others.Where(Moves).ToList();
            if (stop.Count > 0) yield return (broken, stop);
        }
        bool Moves(Component c) => go.ContainsKey(c) && !chosen.Contains(c);
    }
}
