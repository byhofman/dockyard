using PublishedPort = Dockyard.Dashboard.Store.PublishedPort;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Parts.Logs;
using Dockyard.Dashboard.Parts.Terminals;
using Dockyard.Dashboard.Sections;
using Dockyard.Dashboard.Store;
using Dockyard.Engine;
using Dockyard.Shared;

namespace Dockyard.Dashboard.Features.Containers;

sealed class ContainersViewModel : ListSection, ISearchable
{
    readonly StatsSampler sampler;
    readonly DashboardSettings settings = DashboardSettings.Current;
    readonly Selection<object> selection;
    IDisposable? detail;

    readonly INavigator navigator;
    readonly ILogPanel logs;
    readonly IClusterRows clusters;

    public ContainersViewModel(INotifier notices, INavigator navigator, EngineSession session, ToolCheck tools, ILogPanel logs,
        IClusterRows clusters, ComposeProjects.Runner? compose = null) : base(notices, session)
    {
        this.navigator = navigator;
        this.logs = logs;
        this.clusters = clusters;
        Tools = tools;
        sampler = new StatsSampler(session);
        Compose = new ComposeProjects(session, notices.Activity, settings, notices.Open, compose);
        selection = new Selection<object>(() => Store.Rows, RowKey, r => r is not SystemRow and not ContainerItem { IsSystem: true });
        selection.Changed += _ => OnPicked();

        // Dockyard's own containers come back by themselves, so Stop says what switches their feature off instead.
        ToggleCommand = new Command<ContainerItem>(i =>
        {
            if (!i.IsSystem) return i.IsRunning ? Stop([i]) : Start([i]);
            if (!i.IsRunning) return Start([i]);
            StopSystem(i);
            return Task.CompletedTask;
        });
        RestartCommand = new Command<ContainerItem>(i => Restart([i]));
        AskRemoveCommand = new Command<ContainerItem>(i => { if (!i.IsSystem) AskRemove([i]); return Task.CompletedTask; });
        ExecCommand = new Command<ContainerItem>(Exec);
        OpenPortCommand = new Command<PublishedPort>(OpenPort);
        ToggleProjectCommand = new Command<ProjectRow>(p => { Store.ToggleProject(p.Name); return Task.CompletedTask; });
        ProjectStartStopCommand = new Command<ProjectRow>(p => WithProject(p, d => d.StartOrStop()));
        ProjectRestartCommand = new Command<ProjectRow>(p => WithProject(p, d => d.RestartCommand.CanExecute(null) ? d.Restart() : Task.CompletedTask));
        ProjectDownCommand = new Command<ProjectRow>(p => { Compose.AskDown(p.Project); return Task.CompletedTask; });
        ToggleClusterCommand = new Command<ClusterRow>(k => { Store.ToggleProject(k.Key); return Task.CompletedTask; });
        ToggleSystemCommand = new Command<SystemRow>(_ => { Store.ToggleProject(SystemRow.Key); return Task.CompletedTask; });
        ClusterStartStopCommand = new Command<ClusterRow>(k => clusters.StartOrStop(k.Cluster));
        OpenClusterCommand = new Command<ClusterRow>(k => { SelectedRow = k; return Task.CompletedTask; });

        StartPickedCommand = new Command(() => StartOrStopPicked(stop: false), () => PickedContainers.Any(c => !c.IsRunning) || PickedClusters.Any(c => !c.IsRunning));
        StopPickedCommand = new Command(() => StartOrStopPicked(stop: true), () => PickedContainers.Any(c => c.IsRunning) || PickedClusters.Any(c => c.Nodes.Any(n => n.IsRunning)));
        RestartPickedCommand = new Command(() => Restart(PickedContainers), () => PickedContainers.Count > 0);
        RemovePickedCommand = new Command(() => { AskRemove(PickedContainers); return Task.CompletedTask; }, () => PickedContainers.Count > 0);
        LogsPickedCommand = new Command(OpenPickedLogs, () => PickedContainers.Count > 1);
        ClearSelectionCommand = new Command(() => { SelectedRow = null; return Task.CompletedTask; });
        OpenComposeFileCommand = new Command(async () =>
        {
            if (PickComposeFile is { } pick && await pick() is { } path) await OpenComposeFile(path);
        }, () => tools.HasCompose);
        tools.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ToolCheck.HasCompose)) OpenComposeFileCommand.Refresh(); };

        Sort = new ListSort<ContainerColumn>("containers", ContainerColumn.Type, settings);
        Sort.Changed += () => Store.Order = new ContainerOrder(Sort.Column, Sort.Descending);
        Store.Order = new ContainerOrder(Sort.Column, Sort.Descending);
        Store.SetRecents(settings.RecentCompose);
        Store.ShowSystem = settings.ShowSystemContainers;
        Store.RowsChanging += selection.Keep;
        Store.RowsChanged += () =>
        {
            RestoreSelection();
            Raise(nameof(IsEmpty), nameof(Summary));
            sampler.Update();
        };
        session.Connected += sampler.Update;
        session.PropertyChanged += OnSessionChanged;
    }

    public IClusterRows Clusters => clusters;

    // Up, stop, down and the compose files the list remembers, for the rows here and the project's detail alike.
    public ComposeProjects Compose { get; }

    // Kind clusters, Compose projects, then containers of their own, unless a column header says otherwise.
    public ListSort<ContainerColumn> Sort { get; }

    public string Summary
    {
        get
        {
            var all = Store.Items.Where(c => !c.IsSystem).ToList();
            var running = all.Count(c => c.IsRunning);
            var hidden = ShowSystem ? 0 : Store.Items.Count(c => c.IsSystem);
            return (all.Count == 1 ? $"1 container, {running} running" : $"{all.Count} containers, {running} running")
                + (hidden > 0 ? $", {hidden} of Dockyard's hidden" : "");
        }
    }

    // The view's file picker: the path picked, or null when the person cancelled.
    public Func<Task<string?>>? PickComposeFile { get; set; }
    public Command OpenComposeFileCommand { get; }
    public Command LogsPickedCommand { get; }
    public ContainerStore Store => Session.Containers;
    public bool IsEmpty => Session.IsConnected && Store.Rows.Count == 0;

    public Command<ContainerItem> ToggleCommand { get; }
    public Command<ContainerItem> RestartCommand { get; }
    public Command<ContainerItem> AskRemoveCommand { get; }
    public Command<ContainerItem> ExecCommand { get; }
    public Command<PublishedPort> OpenPortCommand { get; }
    public Command<ProjectRow> ToggleProjectCommand { get; }
    public Command<ProjectRow> ProjectStartStopCommand { get; }
    public Command<ProjectRow> ProjectRestartCommand { get; }
    public Command<ProjectRow> ProjectDownCommand { get; }
    public Command<ClusterRow> ToggleClusterCommand { get; }
    public Command<SystemRow> ToggleSystemCommand { get; }
    public Command<ClusterRow> ClusterStartStopCommand { get; }
    public Command<ClusterRow> OpenClusterCommand { get; }
    public Command StartPickedCommand { get; }
    public Command StopPickedCommand { get; }
    public Command RestartPickedCommand { get; }
    public Command RemovePickedCommand { get; }
    public Command ClearSelectionCommand { get; }

    public ObservableCollection<object> SelectedItems => selection.Items;
    public int SelectionCount => selection.Count;
    public bool HasMany => selection.HasMany;

    public string SelectionText
    {
        get
        {
            var n = PickedContainers.Count;
            return $"{SelectionCount} selected" + (SelectedItems.Any(r => r is ProjectRow) ? $" ({(n == 1 ? "1 container" : $"{n} containers")})" : "");
        }
    }

    // Dockyard's own rows cannot be picked, so all is every row but those.
    public bool? AllSelected
    {
        get => selection.All;
        set => selection.All = value;
    }

    // What switches the container's feature off: a setting, in Settings, or the cluster it serves.
    void StopSystem(ContainerItem item)
    {
        var service = item.Labels.GetValueOrDefault(ContainerLabels.Service);
        string? setting = service switch { "dns" or "etcd" => "domains", "proxy" => "proxy", _ => null };
        if (setting is not null) navigator.ShowSection(SectionId.Settings);
        Notices.ShowInfo(SystemHint(item));
    }

    internal static string SystemHint(ContainerItem item) => item.Labels.GetValueOrDefault(ContainerLabels.Service) switch
    {
        "dns" => $"{item.Name} is the DNS server of every container: it answers names under dockyard.internal and passes the rest to your network's DNS. It always runs with the engine. To stop the names, turn off Container domains in Settings.",
        "proxy" => $"{item.Name} serves http and https://<name>.dockyard.internal and the ingress of kind clusters. Turn off Container domains in Settings to remove it, or only Trusted HTTPS to keep plain http.",
        "etcd" => $"{item.Name} holds the names kind clusters publish with external-dns. Turn off Container domains in Settings to remove it.",
        "cloud-provider-kind" => $"{item.Name} gives LoadBalancer services in kind clusters an address. It goes when no running cluster has its load balancer on: switch that off in a cluster's definition.",
        "nfs" => $"{item.Name} serves NFS storage to the kind clusters that use it, and goes when the last of them is deleted.",
        _ => $"{item.Name} is one of Dockyard's own containers, which Dockyard starts and removes itself.",
    };

    // A picked project stands for all of its containers.
    public IReadOnlyList<ContainerItem> PickedContainers => SelectedItems
        .SelectMany(r => r switch
        {
            ContainerItem { IsSystem: false } c => [c],
            ProjectRow p => p.Project.Services.SelectMany(s => s.Containers),
            _ => [],
        })
        .DistinctBy(c => c.Id)
        .ToList();

    public bool ShowSystem
    {
        get => Store.ShowSystem;
        set
        {
            if (Store.ShowSystem == value) return;
            Store.ShowSystem = value;
            settings.ShowSystemContainers = value;
            settings.Save();
            Raise(nameof(ShowSystem), nameof(Summary));
        }
    }

    IReadOnlyList<KindCluster> PickedClusters => SelectedItems.OfType<ClusterRow>().Select(r => r.Cluster).ToList();

    // A cluster's nodes start control plane first, and its load balancer proxies go with it, so clusters go through Clusters.
    async Task StartOrStopPicked(bool stop)
    {
        foreach (var cluster in PickedClusters.Where(c => stop ? c.Nodes.Any(n => n.IsRunning) : !c.IsRunning))
            await (stop ? clusters.Stop(cluster) : clusters.Start(cluster));
        var containers = PickedContainers.Where(c => c.IsRunning == stop).ToList();
        if (containers.Count > 0) await (stop ? Stop(containers) : Start(containers));
    }

    Task Start(IReadOnlyList<ContainerItem> items) => Each("Starting", items, i => i.Name, (c, i) => c.StartContainerAsync(i.Id));
    Task Stop(IReadOnlyList<ContainerItem> items) => Each("Stopping", items, i => i.Name, (c, i) => c.StopContainerAsync(i.Id));
    Task Restart(IReadOnlyList<ContainerItem> items) => Each("Restarting", items, i => i.Name, (c, i) => c.RestartContainerAsync(i.Id));

    public ToolCheck Tools { get; }

    public void OpenLogs(string key, string title, IReadOnlyList<LogSource> sources)
    {
        if (Session.Client is { } client) logs.Open(key, title, client, sources);
    }

    public void OpenLogsSideBySide(IReadOnlyList<(string Title, LogSource Source)> containers)
    {
        if (Session.Client is { } client) logs.OpenSideBySide(client, containers);
    }

    // A container started with a TTY has a raw log stream rather than a multiplexed one, and each says which it is.
    async Task OpenPickedLogs()
    {
        if (Session.Client is not { } client) return;
        var picked = new List<(string, LogSource)>();
        foreach (var item in PickedContainers)
        {
            bool tty;
            try { tty = (await client.InspectContainerAsync(item.Id)).Config.Tty; }
            catch (Exception ex) when (ex is DockerException or EngineUnavailableException or IOException) { tty = false; }
            picked.Add((item.Name, new LogSource(item.Id, tty, null)));
        }
        OpenLogsSideBySide(picked);
    }

    public object? SelectedRow
    {
        get => selection.Single;
        set
        {
            if (selection.IsRebuilding) return;
            selection.Pick(value is null ? [] : [value]);
        }
    }

    public ContainerItem? Selected => SelectedRow as ContainerItem;
    public ProjectRow? SelectedProject => SelectedRow as ProjectRow;

    public object? Detail
    {
        get => detail;
        private set { if (Set(ref detail, value as IDisposable)) Raise(nameof(HasDetail)); }
    }

    public bool HasDetail => Detail is not null;

    public void ApplySearch(string text) => Store.Filter = text;

    // The list's own rows, so hidden helpers stay hidden, but each only for what it says itself. The list's own order puts
    // clusters first, so a cluster's group comes before its containers'.
    public IEnumerable<SearchResult> Find(string text) => ContainerStore.BuildRows(Store.Items, text).Select(r => r switch
    {
        ClusterRow k when k.Name.Contains(text, StringComparison.OrdinalIgnoreCase) => new SearchResult(k.Name, k.Location, k, "Clusters", "IconClusters"),
        ProjectRow p when p.Name.Contains(text, StringComparison.OrdinalIgnoreCase) => new SearchResult(p.Name, p.Summary, p, "Compose projects", "IconCompose"),
        ContainerItem c when ContainerStore.Matches(c, text) => new SearchResult(c.Name, c.InProject ? $"{c.Project} · {c.Image}" : c.Image, c),
        _ => null,
    }).OfType<SearchResult>();

    // A container in a folded project or cluster unfolds it, so the row is there to pick.
    public void Reveal(object row)
    {
        if (row is ContainerItem { InProject: true } inProject) Store.Expand(inProject.Project);
        if (row is ContainerItem item && ContainerStore.ClusterOf(item) is { } cluster) Store.Expand(ClusterRow.KeyPrefix + cluster);
        if (row is ContainerItem or ProjectRow or ClusterRow) selection.PickKey(RowKey(row));
        else selection.Pick([]);
    }

    public void SetVisible(string id, bool visible) => sampler.SetVisible(id, visible);

    public void CloseDetail() => SelectedRow = null;

    public async Task OpenComposeFile(string path)
    {
        var name = ComposeCli.DefaultProjectName(path);
        Compose.Remember(path, name);
        if (Store.FindProject(name) is { } row)
        {
            SelectedRow = row;
            if (Detail is ComposeDetailViewModel d) await d.Up();
        }
    }

    public void Shutdown()
    {
        detail?.Dispose();
        sampler.StopAll();
    }

    static string RowKey(object row) => row switch
    {
        ContainerItem c => "c:" + c.Id,
        ProjectRow p => "p:" + p.Name,
        ClusterRow k => k.Key,
        SystemRow => SystemRow.Key,
        _ => "",
    };

    void OnPicked()
    {
        RaiseSelection();
        foreach (var c in new[] { StartPickedCommand, StopPickedCommand, RestartPickedCommand, RemovePickedCommand, LogsPickedCommand }) c.Refresh();
        ShowDetail(selection.Single);
    }

    void RaiseSelection() => Raise(nameof(SelectedRow), nameof(SelectionCount), nameof(HasMany), nameof(SelectionText), nameof(AllSelected));

    void ShowDetail(object? row)
    {
        switch (row)
        {
            case ContainerItem item when Detail is ContainerDetailViewModel d && d.Item == item:
            case ProjectRow p when Detail is ComposeDetailViewModel cd && cd.Project.Name == p.Name:
            case ClusterRow k when Detail is IClusterDetail kd && kd.Name == k.Name:
                return;
        }
        detail?.Dispose();
        Detail = row switch
        {
            ContainerItem item => new ContainerDetailViewModel(this, Session, item, Notices.ShowError, showInfo: Notices.ShowInfo),
            ProjectRow p => new ComposeDetailViewModel(this, Session, p.Project, Notices.ShowError, Tools),
            ClusterRow k => clusters.Detail(k.Cluster, () => SelectedRow = null),
            _ => null,
        };
    }

    // The store makes new rows on every change: what was picked stays picked, and an open detail stays open while its
    // container exists, also when the filter hides it.
    void RestoreSelection()
    {
        var rows = selection.Restore(announce: false);
        if (Detail is ComposeDetailViewModel compose && Store.FindProject(compose.Project.Name) is { } p) compose.Update(p.Project);
        if (rows.Count == 0 && Detail is ContainerDetailViewModel d && Store.Get(d.Item.Id) is not null)
        {
            RaiseSelection();
            return;
        }
        selection.Announce();
    }

    Task WithProject(ProjectRow row, Func<ComposeDetailViewModel, Task> action)
    {
        SelectedRow = row;
        return Detail is ComposeDetailViewModel d ? action(d) : Task.CompletedTask;
    }

    void OnSessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(EngineSession.State))
        {
            Raise(nameof(IsEmpty));
            if (!Session.IsConnected)
            {
                sampler.StopAll();
                SelectedRow = null;
            }
        }
    }

    public void AskRemove(IReadOnlyList<ContainerItem> items)
    {
        if (items.Count == 0) return;
        var running = items.Count(i => i.IsRunning);
        var title = items.Count == 1 ? $"Remove {items[0].Name}?" : $"Remove {items.Count} containers?";
        var message = items.Count == 1
            ? (items[0].IsRunning ? "It is running and is stopped first. " : "") + "Its own changes to files go with it; volumes stay."
            : (running > 0 ? $"{(running == 1 ? "1 of them is" : $"{running} of them are")} running and stopped first. " : "") + "Their own changes to files go with them; volumes stay.";
        Notices.Open(new Dialog(title, message, "Remove", d => d.ForEach(items, "Removing", i => i.Name,
            i => (Session.Client ?? throw new InvalidOperationException("The engine is not connected.")).RemoveContainerAsync(i.Id, force: i.IsRunning)), danger: true));
    }

    internal ProcessCommand ExecTerminal(ContainerItem item, TerminalApp terminal) =>
        Parts.Terminals.ExecCommand.Build(Session.CliContext, item.Id, item.Name, Session.IsWindowsEngine, terminal, DockerCli.Path());

    Task Exec(ContainerItem item)
    {
        if (!item.IsRunning)
        {
            Notices.ShowError($"{item.Name} is not running.");
            return Task.CompletedTask;
        }
        if (Parts.Terminals.ExecCommand.FindTerminal() is not { } terminal)
        {
            Notices.ShowError("No terminal found. Set the TERMINAL environment variable to your terminal emulator.");
            return Task.CompletedTask;
        }
        var command = ExecTerminal(item, terminal);
        try { command.Start(); }
        catch (Exception ex)
        {
            Notices.ShowError($"Could not open a terminal: {Failures.Explain(ex, "terminal")}");
        }
        return Task.CompletedTask;
    }

    Task OpenPort(PublishedPort port)
    {
        try { Process.Start(new ProcessStartInfo(port.Url) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { Notices.ShowError($"Could not open {port.Url}: {Failures.Explain(ex, "open")}"); }
        return Task.CompletedTask;
    }

    public async Task OpenVolume(string name)
    {
        if (!await navigator.OpenVolume(name)) Notices.ShowError($"There is no volume {name} any more.");
    }
}
