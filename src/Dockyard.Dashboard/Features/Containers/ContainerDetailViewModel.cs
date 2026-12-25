using System.ComponentModel;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Parts.Files;
using Dockyard.Dashboard.Parts.Logs;
using Dockyard.Dashboard.Store;
using Dockyard.Engine;

namespace Dockyard.Dashboard.Features.Containers;

sealed class ContainerDetailViewModel : Observable, IDisposable
{
    readonly EngineSession session;
    readonly Action<string> showError;
    readonly HostOs host;
    readonly Action<string> showInfo;
    CancellationTokenSource? probing;
    CancellationTokenSource? probingHere;
    IReadOnlyDictionary<string, FolderMark> marks = new Dictionary<string, FolderMark>();
    InspectViewModel? inspect;
    FileBrowserViewModel? files;
    string? domain;
    bool https;
    string domainPort = "";
    string domainPortNote = "";
    int selectedTab;
    bool? tty;
    bool disposed;

    public ContainerDetailViewModel(ContainersViewModel actions, EngineSession session, ContainerItem item, Action<string> showError, HostOs? host = null,
        Action<string>? showInfo = null)
    {
        this.host = host ?? HostFolder.Current;
        this.showInfo = showInfo ?? (_ => { });
        Copies = new FileCopies((path, to, ct) => session.Client is { } c ? ContainerFiles.SaveToAsync(c, item.Id, path, to, ct) : throw new InvalidOperationException("The engine is not connected."));
        OpenLinkCommand = new Command<ContainerLink>(OpenLink);
        Actions = actions;
        this.session = session;
        this.showError = showError;
        Item = item;
        AskRemoveCommand = new Command(() => { actions.AskRemove([item]); return Task.CompletedTask; });
        CloseCommand = new Command(() => { actions.CloseDetail(); return Task.CompletedTask; });
        OpenLogsCommand = new Command(() => { actions.OpenLogs(item.Id, item.Name, [new LogSource(item.Id, tty ?? false, null)]); return Task.CompletedTask; });
        ApplyDomainPortCommand = new Command(ApplyDomainPort);
        OpenDomainCommand = new Command(() =>
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(DomainUrl) { UseShellExecute = true })?.Dispose();
            return Task.CompletedTask;
        });
        item.PropertyChanged += OnItemChanged;
        _ = Load();
        _ = LoadDomain();
    }

    public ContainersViewModel Actions { get; }
    public ContainerItem Item { get; }
    public LogsViewModel Logs { get; } = new();
    public Command AskRemoveCommand { get; }
    public Command CloseCommand { get; }
    public Command OpenLogsCommand { get; }
    public Command<ContainerLink> OpenLinkCommand { get; }
    internal FileCopies Copies { get; init; }
    public const int FilesTab = 1;

    // Made when the tab is opened: Avalonia only sets a tab's content then, and that is what starts the first listing.
    public FileBrowserViewModel? Files => files ??= session.Client is { } client
        ? new FileBrowserViewModel(new ContainerFileSource(client, Item.Id, "/", canWrite: true,
            listFolder: session.IsWindowsEngine ? null : (dir, ct) => ExecListing.ListAsync(ListingArgs(dir), dir, ct)), showError)
        { Marks = marks }
        : null;

    internal string[] ListingArgs(string directory) => ExecListing.Args(session.CliContext, Item.Id, directory);

    public string? Domain { get => domain; private set { if (Set(ref domain, value)) Raise(nameof(HasDomain), nameof(DomainUrl)); } }
    public bool HasDomain => domain is not null;
    public string DomainUrl => $"{(https ? "https" : "http")}://{domain}";
    public string DomainPort { get => domainPort; set => Set(ref domainPort, value); }
    public string DomainPortNote { get => domainPortNote; private set => Set(ref domainPortNote, value); }
    public Command ApplyDomainPortCommand { get; }
    public Command OpenDomainCommand { get; }

    async Task LoadDomain()
    {
        if (session.Client is not { } client || AgentClient.For(client.Endpoint) is not { } agent) return;
        try { Show(await agent.DomainsAsync()); }
        catch (Exception e) when (e is IOException or System.Net.Sockets.SocketException or InvalidOperationException) { }
    }

    void Show(DomainList list)
    {
        if (disposed) return;
        https = list.Https;
        Raise(nameof(DomainUrl));
        var mine = list.Domains.Where(d => d.ContainerId == Item.Id).ToList();
        var first = mine.OrderBy(d => d.Domain.Length).FirstOrDefault();
        Domain = first?.Domain;
        DomainPort = first?.Port?.ToString() ?? "";
        DomainPortNote = first switch
        {
            null => "",
            { PortIsChosen: true } => "Port chosen here. Empty it to detect it again.",
            { Port: null } => "No port found yet. Enter the one this container serves on.",
            _ => "Detected. Change it if this is the wrong port.",
        };
    }

    // Empty goes back to detecting, which is the way back from a wrong choice.
    async Task ApplyDomainPort()
    {
        if (session.Client is not { } client || AgentClient.For(client.Endpoint) is not { } agent) return;
        int? port = null;
        if (DomainPort.Trim().Length > 0)
        {
            if (!int.TryParse(DomainPort.Trim(), out var parsed) || !PortNumber.IsValid(parsed))
            {
                showError($"'{DomainPort}' is not a port");
                return;
            }
            port = parsed;
        }
        try { Show(await agent.ChoosePortAsync(Item.Id, port)); }
        catch (Exception e) when (e is IOException or System.Net.Sockets.SocketException or InvalidOperationException) { showError($"{Item.Name}: {Failures.Explain(e, "container")}"); }
    }

    public InspectViewModel? Inspect { get => inspect; private set => Set(ref inspect, value); }
    public int SelectedTab { get => selectedTab; set => Set(ref selectedTab, value); }

    async Task Load()
    {
        if (session.Client is not { } client) return;
        try
        {
            var details = await client.InspectContainerAsync(Item.Id);
            if (disposed) return;
            tty = details.Config.Tty;
            Show(details);
            Logs.Start(client, Item.Id, details.Config.Tty);
        }
        catch (Exception ex) when (!disposed)
        {
            showError($"{Item.Name}: {Failures.Explain(ex, "container")}");
        }
    }

    void Show(ContainerInspect details)
    {
        Inspect = new InspectViewModel(details, HostFolderOf,
            session.Client is { } c ? HostPathScope.For(host, session.Engine, c.Endpoint.Kind, c.IsWindows) : default);
        _ = ProbePaths(Inspect);
        _ = ProbePathsHere(Inspect);
        marks = InspectViewModel.MountMarks(details, HostFolderOf).ToDictionary(m => m.Key,
            m => new FolderMark(m.Value.Text, m.Value.Tip, m.Value.Link is { } link ? () => OpenLink(link) : null));
        if (files is not null) files.Marks = marks;
    }

    // Only paths that are there become links, so none leads to nothing; the details show at once and the links follow.
    async Task ProbePaths(InspectViewModel shown)
    {
        if (session.Client is not { } client || client.IsWindows) return;
        probing?.Cancel();
        var cancel = probing = new CancellationTokenSource();
        try
        {
            var found = await PathProbe.FoldersAsync((path, ct) => client.StatPathAsync(Item.Id, path, ct), shown.Paths(), cancel.Token);
            if (!disposed && Inspect == shown) shown.ShowPaths(found);
        }
        catch (Exception e) when (e is OperationCanceledException or EngineUnavailableException) { }
    }

    async Task ProbePathsHere(InspectViewModel shown)
    {
        probingHere?.Cancel();
        var cancel = probingHere = new CancellationTokenSource();
        try
        {
            var found = await HostPaths.FindAsync(HostPaths.Stat, shown.PathsHere(), cancel.Token);
            if (!disposed && Inspect == shown) shown.ShowPathsHere(found);
        }
        catch (OperationCanceledException) { }
    }

    string? HostFolderOf(string source) =>
        session.Client is { } c ? HostFolder.For(host, session.Engine, c.Endpoint.Kind, c.IsWindows, source) : null;

    internal Task OpenLink(ContainerLink link)
    {
        switch (link.Kind)
        {
            case ContainerLinkKind.Volume:
                return Actions.OpenVolume(link.Target);
            case ContainerLinkKind.HostFolder:
                OpenHostFolder(link.Target);
                break;
            case ContainerLinkKind.HostFile:
                OpenHostFile(link.Target);
                break;
            case ContainerLinkKind.Folder:
                SelectedTab = FilesTab;
                return Files?.GoTo(link.Target) ?? Task.CompletedTask;
            case ContainerLinkKind.File:
                return OpenCopy(link.Target);
        }
        return Task.CompletedTask;
    }

    async Task OpenCopy(string path)
    {
        try
        {
            var copy = await Copies.OpenAsync(path);
            showInfo($"Opened a copy of {path} from {Item.Name}: {copy}. It is read-only, and changes to it are not written back into the container.");
        }
        catch (Exception e) when (e is DockerException or IOException or UnauthorizedAccessException or EngineUnavailableException or InvalidOperationException or System.ComponentModel.Win32Exception or InvalidDataException)
        {
            showError($"{path}: {Failures.Explain(e, "files")}");
        }
    }

    internal Action<string> FolderOpener { get; init; } = FileManager.Open;
    internal Action<string> FileOpener { get; init; } = SystemApp.Open;

    // The real file, so edits count. It is looked at again, as it may have become something the system would run.
    void OpenHostFile(string path)
    {
        switch (HostPaths.Stat(path))
        {
            case HostItem.File:
                try { FileOpener(path); }
                catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or InvalidOperationException) { showError($"{path}: {Failures.Explain(e, "open")}"); }
                break;
            case HostItem.Program:
                OpenHostFolder(Path.GetDirectoryName(path) ?? path);
                break;
            default:
                showError($"{path} is not there on this computer any more.");
                break;
        }
    }

    // A file bound on its own opens the folder it is in.
    void OpenHostFolder(string path)
    {
        var folder = File.Exists(path) ? Path.GetDirectoryName(path) ?? path : path;
        if (!Directory.Exists(folder))
        {
            showError($"{folder} is not there on this computer any more.");
            return;
        }
        if (!FileManager.CanOpen(folder))
        {
            showError($"{folder} cannot be opened as you: its owner keeps it to themselves.");
            return;
        }
        try { FolderOpener(folder); }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or InvalidOperationException) { showError($"{folder}: {Failures.Explain(e, "open")}"); }
    }

    void OnItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ContainerItem.State) || disposed) return;
        if (Item.IsRunning && session.Client is { } client && tty is { } isTty)
        {
            Logs.Start(client, Item.Id, isTty);
            _ = RefreshInspect(client);
        }
    }

    async Task RefreshInspect(DockerClient client)
    {
        try
        {
            var details = await client.InspectContainerAsync(Item.Id);
            if (!disposed) Show(details);
        }
        catch (DockerException) { }
    }

    public void Dispose()
    {
        disposed = true;
        Item.PropertyChanged -= OnItemChanged;
        Logs.Dispose();
        probing?.Cancel();
        probingHere?.Cancel();
        files?.Dispose();
        Copies.Dispose();
    }
}
