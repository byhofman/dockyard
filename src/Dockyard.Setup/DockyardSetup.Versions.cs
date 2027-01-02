using Dockyard.Core;
using Dockyard.Kind;

namespace Dockyard.Setup;

// Which versions go together, and going back to the one before an update.
public sealed partial class DockyardSetup
{
    // The updates that would break a rule are held back, and their rows say which; one that only waits for a counterpart
    // the cooldown still holds is offered on the day that one is.
    async Task<IReadOnlyList<ComponentCheck>> HoldBack(IReadOnlyList<ComponentCheck> checks)
    {
        var offered = checks.Where(c => c.Row.CanUpdate && VersionRules.Components.Contains(c.Component)).ToDictionary(c => c.Component, c => c.Latest!.Version);
        if (offered.Count == 0) return checks;
        var now = await Facts(checks);
        var plan = UpdatePlan.For(now, offered, Chosen(offered));
        if (plan.HeldBack.Count == 0) return checks;
        var waiting = checks.Where(c => c.Row.WaitsUntil is not null).ToDictionary(c => c.Component);
        return checks.Select(c =>
        {
            if (!plan.HeldBack.TryGetValue(c.Component, out var broken)) return c;
            var late = broken.Movers.Concat(broken.Others).Where(waiting.ContainsKey).ToDictionary(o => o, o => waiting[o].Latest!.Version);
            var fits = late.Count > 0 && VersionRules.New(now, now.With(offered).With(late)).All(b => b.Key != broken.Key);
            return c with { Row = c.Row with { CanUpdate = false, HeldBack = fits ? null : $"{broken.Text}.", WaitsUntil = fits ? late.Keys.Max(o => waiting[o].Row.WaitsUntil) : null } };
        }).ToList();
    }

    HashSet<Component> Chosen(IEnumerable<KeyValuePair<Component, SemVer>> versions) =>
        versions.Where(v => IsHeldAt(v.Key, v.Value)).Select(v => v.Key).ToHashSet();

    // What the rules look at, from the check where it has it.
    async Task<VersionFacts> Facts(IReadOnlyList<ComponentCheck>? checks = null, bool startEngine = false)
    {
        Dictionary<Component, SemVer> installed = [];
        var known = (checks ?? []).ToDictionary(c => c.Component);
        var found = await Task.WhenAll(Catalog.Where(c => VersionRules.Components.Contains(c.Id)).Select(async c =>
            (c.Id, Version: known.TryGetValue(c.Id, out var check) ? check.Installed : await InstalledIfKnown(c, startEngine))));
        foreach (var (id, version) in found) if (version is not null) installed[id] = version;
        return new VersionFacts(installed) { Clusters = ClusterVersions(), Needs = Needs(), Title = id => Find(id).Title };
    }

    // As far as the releases were looked up: components.json says it of the latest ones only.
    Dictionary<(Component, SemVer), IReadOnlyDictionary<Component, SemVer>> Needs()
    {
        Dictionary<(Component, SemVer), IReadOnlyDictionary<Component, SemVer>> needs = [];
        foreach (var (component, known) in newest)
            if (known.Release is { Requires: { } requires } release) needs[(component, release.Version)] = ByComponent(requires);
        // This app's own release says it of itself, and of the apps released with it, also without a connection.
        if (SemVer.Find(Paths.AppVersion) is { } own && own != ComponentIndex.Development)
            foreach (var app in VersionRules.Apps)
                if (ComponentIndex.OwnRequirements(app, own) is { } requires) needs.TryAdd((app, own), ByComponent(requires));
        return needs;
    }

    Dictionary<Component, SemVer> ByComponent(IReadOnlyDictionary<string, SemVer> requires) =>
        requires.Where(r => ComponentIndex.ComponentOf(r.Key) is { } id && Catalog.Any(c => c.Id == id)).ToDictionary(r => ComponentIndex.ComponentOf(r.Key)!.Value, r => r.Value);

    // A component that cannot say its version breaks no rule. Only an update starts an engine to find out.
    async Task<SemVer?> InstalledIfKnown(ComponentInfo c, bool startEngine = false)
    {
        try { return !startEngine && c.CheckNeedsEngine is { } needs && !await host.IsRunning(needs) ? null : await Task.Run(() => host.Installed(c.Id)); }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { return null; }
    }

    IReadOnlyList<ClusterVersion> ClusterVersions()
    {
        try
        {
            return ClusterDefinitions.Names(ClusterFolder)
                .Select(name => (name, Version: SemVer.Find(ClusterDefinitions.Load(name, ClusterFolder)?.KubernetesVersion)))
                .Where(c => c.Version is not null).Select(c => new ClusterVersion(c.name, c.Version!)).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    // What was asked for by name, with the other parts of Dockyard that have to move in the same step. An update that would
    // still break a rule is refused: who wants it anyway holds the component at that version, and is warned there.
    async Task<List<(Component Component, Release? Release)>> Together(List<(Component Component, Release? Release)> items, Action<string> log)
    {
        var wanted = items.Where(i => i.Release is not null && VersionRules.Components.Contains(i.Component)).ToDictionary(i => i.Component, i => i.Release!.Version);
        if (wanted.Count == 0) return items;
        var now = await Facts(startEngine: items.Any(i => i.Release?.Requires is { Count: > 0 }));
        var others = (wanted.Keys.Any(VersionRules.Parts.Contains) ? VersionRules.Parts : []).Where(c => !wanted.ContainsKey(c) && now.Installed.ContainsKey(c) && HeldAt(c) is null).ToList();
        var available = (await Task.WhenAll(others.Select(async c => (Component: c, Release: await Latest(c)))))
            .Where(o => o.Release is { } r && r.Version > now.Installed[o.Component]).ToDictionary(o => o.Component, o => o.Release!);
        now = now with { Needs = Needs() };
        var chosen = Chosen(wanted);
        var go = UpdatePlan.Together(now, wanted, available.ToDictionary(a => a.Key, a => a.Value.Version), chosen);
        if (UpdatePlan.Stops(now, go, chosen).ToList() is [var (broken, stop), ..])
            throw new InvalidOperationException($"{broken.Text}. {VersionRules.List(stop.Select(c => Find(c).Title))} can still go there when you choose that version: dockyard component target {Name(Find(stop[0]))} {go[stop[0]]}");
        var along = go.Keys.Except(wanted.Keys).ToList();
        if (along.Count > 0) log($"{VersionRules.List(along.Select(c => Find(c).Title))} {(along.Count == 1 ? "moves" : "move")} in the same step, since these versions belong together");
        return [.. items, .. along.Select(c => (c, (Release?)available[c]))];
    }

    async Task<Release?> Latest(Component id)
    {
        var release = newest.TryGetValue(id, out var known) && known.Target == HeldAt(id) ? known.Release : null;
        if (release is not null) return release;
        release = await host.Latest(id);
        newest[id] = (release, HeldAt(id));
        return release;
    }

    // What an update left, as the components themselves say it: the version before it is the one to go back to, and one that
    // did not move is said, since a package manager can finish without an error and have changed nothing.
    async Task<IReadOnlyList<Component>> Moved(IReadOnlyList<(Component Component, Release? Release)> items, IReadOnlyDictionary<Component, SemVer> before, bool exits, Action<string> log)
    {
        List<(Component, SemVer)> moves = [];
        var earlier = PreviousVersions.Read(settings.Folder);
        List<Component> done = [];
        foreach (var (component, release) in items)
        {
            var from = before.GetValueOrDefault(component);
            // Replaced once this process has gone, so there is nothing to read yet.
            var after = exits ? release?.Version : await InstalledIfKnown(Find(component));
            // One that went back has nothing to go back to: the version it left is the one the user did not want.
            if (from is not null && after is not null && after != from && after != earlier.GetValueOrDefault(component)) moves.Add((component, from));
            if (after is null || release is null || after == release.Version || after > from) done.Add(component);
            else log($"{Find(component).Title} is still at {after}, not at {release.Version}");
        }
        PreviousVersions.Moved(settings.Folder, moves);
        return done;
    }

    async Task<IReadOnlyDictionary<Component, SemVer>> InstalledOf(IEnumerable<Component> ids)
    {
        var found = await Task.WhenAll(ids.Select(async id => (id, Version: await InstalledIfKnown(Find(id), startEngine: true))));
        return found.Where(f => f.Version is not null).ToDictionary(f => f.id, f => f.Version!);
    }

    // The rules that holding a component at this version would break, each naming what it concerns.
    public async Task<IReadOnlyList<string>> VersionWarnings(string name, string version)
    {
        var component = Find(name);
        if (TargetVersions.Exact(version) is not { } chosen) throw new ArgumentException($"{version} is not a version; give it as 1.2.3");
        await LookUpNeeds(component.Id);
        var now = await Facts();
        return Texts(VersionRules.New(now, now.With([new(component.Id, chosen)])));
    }

    // What the newest apps need of the engine, which only components.json says; without a connection the rest still counts.
    async Task LookUpNeeds(Component id)
    {
        if (!VersionRules.Parts.Contains(id)) return;
        foreach (var app in VersionRules.Apps.Where(a => Catalog.Any(c => c.Id == a)))
            try { await Latest(app); }
            catch (Exception e) when (e is HttpRequestException or InvalidOperationException or IOException or TaskCanceledException) { }
    }

    static IReadOnlyList<string> Texts(IEnumerable<RuleBreak> breaks) => breaks.Select(b => $"{b.Text}.").ToList();

    // The version a component had before its last update, null when Dockyard has not updated it or it is back there.
    string? Previous(Component id, SemVer? installed) =>
        PreviousVersions.Read(settings.Folder).GetValueOrDefault(id) is { } previous && previous != installed ? previous.ToString() : null;

    // Dockyard's own apps go back together where that is what keeps them of one minor version.
    public async Task<RollBackPlan> PlanRollBack(string name)
    {
        var component = Find(name);
        if (host.NoVersionBecause(component.Id) is { } why) throw new InvalidOperationException($"{component.Title} cannot go back to an earlier version here. {why}");
        await LookUpNeeds(component.Id);
        var now = await Facts();
        var installed = now.Installed.GetValueOrDefault(component.Id) ?? await InstalledIfKnown(component);
        var previous = PreviousVersions.Read(settings.Folder).Where(p => Catalog.Any(c => c.Id == p.Key)).ToDictionary(p => p.Key, p => p.Value);
        if (!previous.TryGetValue(component.Id, out var to)) throw new InvalidOperationException($"No earlier version of {component.Title} is known: Dockyard has not updated it. dockyard component target {Name(component)} <version> chooses one");
        if (to == installed) throw new InvalidOperationException($"{component.Title} is at {to} already, the version before its last update");
        var others = previous.Where(p => p.Key != component.Id && VersionRules.Apps.Contains(p.Key) && now.Installed.TryGetValue(p.Key, out var at) && at != p.Value);
        var go = UpdatePlan.Together(now, new Dictionary<Component, SemVer> { [component.Id] = to }, new Dictionary<Component, SemVer>(others), new HashSet<Component>());
        return new RollBackPlan(
            go.Select(g => (ComponentIds.Name(g.Key), Find(g.Key).Title, (now.Installed.GetValueOrDefault(g.Key) ?? (g.Key == component.Id ? installed : null))?.ToString(), g.Value.ToString())).ToList(),
            Texts(VersionRules.New(now, now.With(go))));
    }

    // Holds them at those versions, so that the next update does not bring back what was just undone.
    public async Task RollBack(RollBackPlan plan, IProgress<SetupProgress> progress)
    {
        foreach (var move in plan.Moves)
            if (!await host.HasVersion(Find(move.Id).Id, TargetVersions.Exact(move.To)!)) throw new InvalidOperationException($"{move.Title} {move.To} cannot be had any more, so nothing was changed");
        settings.Reload();
        var held = plan.Moves.ToDictionary(m => m.Id, m => settings.TargetVersions.GetValueOrDefault(m.Id));
        foreach (var move in plan.Moves) settings.TargetVersions[move.Id] = move.To;
        settings.Save();
        try { await Update(plan.Moves.Select(m => m.Id).ToList(), progress); }
        catch
        {
            // What did not go back is not held there either.
            settings.Reload();
            foreach (var move in plan.Moves)
                if ((await InstalledIfKnown(Find(move.Id)))?.ToString() != move.To)
                {
                    if (held[move.Id] is { } before) settings.TargetVersions[move.Id] = before;
                    else settings.TargetVersions.Remove(move.Id);
                }
            settings.Save();
            throw;
        }
    }
}
