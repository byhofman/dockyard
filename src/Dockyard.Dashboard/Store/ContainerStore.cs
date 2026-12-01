using System.Collections.ObjectModel;
using Dockyard.Engine;
using Dockyard.Dashboard.Features.Resources;

namespace Dockyard.Dashboard.Store;

sealed class ContainerStore
{
    readonly Dictionary<string, ContainerItem> items = new();
    readonly HashSet<string> collapsed = [];
    // Docker never reuses a container id, and a read that raced the removal still returns it, as dead.
    readonly HashSet<string> removed = [];
    List<Features.Resources.RecentCompose> recents = [];
    string filter = "";
    bool showSystem = true;
    ContainerOrder order;

    public ObservableCollection<object> Rows { get; } = [];
    public IReadOnlyCollection<ContainerItem> Items => items.Values;
    public event Action? RowsChanging;
    public event Action? RowsChanged;

    public string Filter
    {
        get => filter;
        set
        {
            if (filter == (value ?? "")) return;
            filter = value ?? "";
            Rebuild();
        }
    }

    public bool ShowSystem
    {
        get => showSystem;
        set
        {
            if (showSystem == value) return;
            showSystem = value;
            Rebuild();
        }
    }

    public ContainerOrder Order
    {
        get => order;
        set
        {
            if (order == value) return;
            order = value;
            Rebuild();
        }
    }

    public ContainerItem? Get(string id) => items.GetValueOrDefault(id);

    public void Reset(IEnumerable<ContainerSummary> all)
    {
        var containers = all.Where(c => !ContainerLabels.IsHidden(c.Labels) && !removed.Contains(c.Id)).ToList();
        var seen = new HashSet<string>();
        foreach (var s in containers)
        {
            seen.Add(s.Id);
            if (!items.TryGetValue(s.Id, out var item)) items[s.Id] = item = new ContainerItem(s.Id);
            item.Update(s);
        }
        foreach (var gone in items.Keys.Where(k => !seen.Contains(k)).ToList()) items.Remove(gone);
        Rebuild();
    }

    public void Upsert(ContainerSummary s)
    {
        if (ContainerLabels.IsHidden(s.Labels) || removed.Contains(s.Id)) return;
        var isNew = !items.TryGetValue(s.Id, out var item);
        if (isNew) items[s.Id] = item = new ContainerItem(s.Id);
        var (name, project, running) = (item!.Name, item.Project, item.IsRunning);
        item.Update(s);
        if (isNew || name != item.Name || project != item.Project || running != item.IsRunning) Rebuild();
    }

    public void Remove(string id)
    {
        removed.Add(id);
        if (items.Remove(id)) Rebuild();
    }

    public void Clear()
    {
        items.Clear();
        removed.Clear();
        Rebuild();
    }

    public void SetRecents(IEnumerable<Features.Resources.RecentCompose> value)
    {
        recents = value.ToList();
        Rebuild();
    }

    public void Expand(string name)
    {
        if (collapsed.Remove(name)) Rebuild();
    }

    public void ToggleProject(string name)
    {
        if (!collapsed.Remove(name)) collapsed.Add(name);
        Rebuild();
    }

    public ProjectRow? FindProject(string name) => Rows.OfType<ProjectRow>().FirstOrDefault(p => p.Name == name);

    void Rebuild()
    {
        var rows = BuildRows(items.Values, filter, recents, collapsed, showSystem, order);
        if (rows.SequenceEqual(Rows)) return;
        RowsChanging?.Invoke();
        Rows.Clear();
        foreach (var r in rows) Rows.Add(r);
        RowsChanged?.Invoke();
    }

    internal static List<object> BuildRows(IEnumerable<ContainerItem> all, string filter,
        IEnumerable<Features.Resources.RecentCompose>? recents = null, IReadOnlySet<string>? collapsed = null, bool showSystem = true,
        ContainerOrder order = default)
    {
        var list = all.ToList();
        var projects = Features.Resources.ComposeCatalog.Build(list, recents ?? []);
        var entries = new List<Entry>();

        foreach (var cluster in Features.Clusters.KindClusters.From(list))
        {
            var clusterMatches = filter.Length == 0 || cluster.Name.Contains(filter, StringComparison.OrdinalIgnoreCase);
            var members = list.Where(c => ClusterOf(c) == cluster.Name).ToList();
            var children = members.Where(c => clusterMatches || Matches(c, filter)).ToList();
            if (!clusterMatches && children.Count == 0) continue;
            var row = new ClusterRow(cluster, collapsed?.Contains(ClusterRow.KeyPrefix + cluster.Name) != true);
            entries.Add(new Entry(EntryKind.Cluster, cluster.Name, FirstImage(members), cluster.IsRunning, row, row.IsExpanded ? children : []));
        }
        foreach (var p in projects)
        {
            var projectMatches = filter.Length == 0 || p.Name.Contains(filter, StringComparison.OrdinalIgnoreCase);
            var members = p.Services.SelectMany(s => s.Containers).ToList();
            var children = members.Where(c => projectMatches || Matches(c, filter)).ToList();
            if (!projectMatches && children.Count == 0) continue;
            var expanded = collapsed?.Contains(p.Name) != true;
            entries.Add(new Entry(EntryKind.Compose, p.Name, FirstImage(members), p.IsRunning, new ProjectRow(p, expanded), expanded ? children : []));
        }
        foreach (var c in list.Where(i => i.Project.Length == 0 && ClusterOf(i) is null && !i.IsSystem && Matches(i, filter)))
            entries.Add(new Entry(EntryKind.Single, c.Name, c.Image, c.IsRunning, c, []));

        var result = new List<object>();
        foreach (var entry in Ordered(entries, order))
        {
            result.Add(entry.Row);
            result.AddRange(Ordered(entry.Children, order));
        }
        var system = list.Where(i => i.IsSystem && ClusterOf(i) is null).OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var shown = system.Where(c => Matches(c, filter)).ToList();
        if (showSystem && shown.Count > 0)
        {
            var row = new SystemRow(system.Count(c => c.IsRunning), system.Count, collapsed?.Contains(SystemRow.Key) != true);
            result.Add(row);
            if (row.IsExpanded) result.AddRange(shown);
        }
        return result;
    }

    enum EntryKind { Cluster, Compose, Single }

    // A row of the list's top level with what it sorts by: a group by its name, its first image and whether any of it runs.
    sealed record Entry(EntryKind Kind, string Name, string Image, bool Running, object Row, List<ContainerItem> Children);

    static string FirstImage(IEnumerable<ContainerItem> members) => members.Select(c => c.Image).Order(StringComparer.OrdinalIgnoreCase).FirstOrDefault() ?? "";

    static List<Entry> Ordered(IEnumerable<Entry> entries, ContainerOrder order)
    {
        Comparison<Entry> primary = order.Column switch
        {
            ContainerColumn.Name => (a, b) => RowOrder.Text(a.Name, b.Name),
            ContainerColumn.Image => (a, b) => RowOrder.Text(a.Image, b.Image),
            ContainerColumn.State => (a, b) => b.Running.CompareTo(a.Running),
            _ => (a, b) => a.Kind.CompareTo(b.Kind),
        };
        return RowOrder.Sort(entries, primary, order.Descending, (a, b) => a.Kind != b.Kind ? a.Kind.CompareTo(b.Kind) : RowOrder.Text(a.Name, b.Name));
    }

    // A cluster's load balancer proxies come after its nodes unless the column says otherwise.
    static List<ContainerItem> Ordered(IEnumerable<ContainerItem> children, ContainerOrder order)
    {
        Comparison<ContainerItem> primary = order.Column switch
        {
            ContainerColumn.Name => (a, b) => RowOrder.Text(a.Name, b.Name),
            ContainerColumn.Image => (a, b) => RowOrder.Text(a.Image, b.Image),
            ContainerColumn.State => (a, b) => b.IsRunning.CompareTo(a.IsRunning),
            _ => (_, _) => 0,
        };
        return RowOrder.Sort(children, primary, order.Descending, (a, b) =>
            Features.Clusters.LoadBalancers.IsProxy(a).CompareTo(Features.Clusters.LoadBalancers.IsProxy(b)) is var c and not 0 ? c : RowOrder.Text(a.Name, b.Name));
    }



    // A node of a kind cluster, or a load balancer proxy for one of its services.
    static string? ClusterOf(ContainerItem i) =>
        i.Labels.GetValueOrDefault(Features.Clusters.KindClusters.ClusterLabel) ?? i.Labels.GetValueOrDefault(Features.Clusters.LoadBalancers.ClusterLabel)
        ?? i.Labels.GetValueOrDefault(Features.Clusters.LoadBalancers.ForwarderClusterLabel);

    internal static bool Matches(ContainerItem i, string filter) =>
        filter.Length == 0
        || i.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
        || i.Image.Contains(filter, StringComparison.OrdinalIgnoreCase)
        || i.Project.Contains(filter, StringComparison.OrdinalIgnoreCase);
}
