using System.Collections.ObjectModel;
using System.ComponentModel;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Parts.Files;
using Dockyard.Dashboard.Parts.Logs;
using Dockyard.Dashboard.Sections;
using Dockyard.Dashboard.Store;
using Dockyard.Engine;
using Dockyard.Hosts;
using Dockyard.Kind;

namespace Dockyard.Dashboard.Features.Clusters;

// A cluster's details as Containers shows them when its row is picked, pointed at it, with its nodes' logs combined. Its
// close button clears the clusters' pick, which closes this too.
sealed class ClusterDetail : Observable, IClusterDetail
{
    public const int StorageTab = 2;
    public const int LogsTab = 4;

    readonly Action close;
    readonly EngineSession session;
    readonly KindCluster cluster;
    int selectedTab;
    string storageNote = "";
    bool readingStorage;

    public ClusterDetail(ClustersViewModel clusters, KindCluster cluster, EngineSession session, ILogPanel logs, Action close)
    {
        Clusters = clusters;
        this.cluster = cluster;
        this.session = session;
        this.close = close;
        ReadVolumes = () => ClusterVolumes.Read(session.CliContext, cluster.Name);
        clusters.PropertyChanged += Closed;
        OpenLogsCommand = new Command(async () =>
        {
            if (session.Client is not { } client) return;
            var sources = await Sources(client);
            logs.OpenSideBySide(client, sources.Select(s => (s.Id, s with { Prefix = null })).ToList());
        });
        RefreshStorageCommand = new Command(ReadStorage, () => !readingStorage);
        OpenVolumeFolderCommand = new Command<ClusterVolumeRow>(row =>
        {
            if (row.HostFolder is { } folder)
                try { FileManager.Open(folder); }
                catch (Exception ex) { StorageNote = $"Could not open {folder}: {Failures.Explain(ex, "volume folder")}"; }
            return Task.CompletedTask;
        });
    }

    public ClustersViewModel Clusters { get; }
    public string Name => cluster.Name;
    public LogsViewModel Logs { get; } = new();
    public Command OpenLogsCommand { get; }
    public Command RefreshStorageCommand { get; }
    public Command<ClusterVolumeRow> OpenVolumeFolderCommand { get; }
    public ObservableCollection<ClusterVolumeRow> Volumes { get; } = [];
    public bool HasVolumes => Volumes.Count > 0;
    public string StorageNote { get => storageNote; private set { if (Set(ref storageNote, value)) Raise(nameof(HasStorageNote)); } }
    public bool HasStorageNote => storageNote.Length > 0;

    // Through the kubectl in the cluster's control plane; the prototype gives it fictive volumes.
    internal Func<Task<IReadOnlyList<ClusterVolume>>> ReadVolumes { get; set; }

    public int SelectedTab
    {
        get => selectedTab;
        set
        {
            if (!Set(ref selectedTab, value)) return;
            if (value == LogsTab) _ = StartLogs();
            else Logs.Dispose();
            if (value == StorageTab) _ = ReadStorage();
        }
    }

    async Task ReadStorage()
    {
        if (readingStorage) return;
        if (!cluster.IsRunning)
        {
            Volumes.Clear();
            Raise(nameof(HasVolumes));
            StorageNote = "Start the cluster to see the volumes its storage provisioned.";
            return;
        }
        readingStorage = true;
        RefreshStorageCommand.Refresh();
        if (Volumes.Count == 0) StorageNote = "Reading the cluster's volumes…";
        try
        {
            var volumes = await ReadVolumes();
            var wsl = OperatingSystem.IsWindows() && session.Engine == EngineId.Linux;
            Volumes.Clear();
            foreach (var v in volumes) Volumes.Add(new ClusterVolumeRow(v, ClusterVolumes.HostFolder(v, wsl, OperatingSystem.IsLinux())));
            StorageNote = volumes.Count == 0 ? "No volumes yet: a persistent volume claim gets one from the storage class it names, or from the default class." : "";
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Text.Json.JsonException or Win32Exception or IOException)
        {
            Volumes.Clear();
            StorageNote = Failures.Explain(ex, "cluster volumes");
        }
        finally
        {
            readingStorage = false;
            RefreshStorageCommand.Refresh();
            Raise(nameof(HasVolumes));
        }
    }

    async Task StartLogs()
    {
        if (session.Client is not { } client) return;
        var sources = await Sources(client);
        if (SelectedTab == LogsTab) Logs.Start(client, sources);
    }

    // kind starts its nodes with a TTY, so their log stream is raw rather than multiplexed; read as multiplexed it
    // shows nothing. Each node says which it is.
    async Task<List<LogSource>> Sources(DockerClient client)
    {
        var sources = new List<LogSource>();
        foreach (var node in cluster.Nodes)
        {
            bool tty;
            try { tty = (await client.InspectContainerAsync(node.Name)).Config.Tty; }
            catch (Exception ex) when (ex is DockerException or EngineUnavailableException or IOException) { tty = true; }
            sources.Add(new LogSource(node.Name, tty, PrefixOf(cluster.Name, node.Name)));
        }
        return sources;
    }

    public static string PrefixOf(string cluster, string node) => node.StartsWith(cluster + "-") ? node[(cluster.Length + 1)..] : node;

    void Closed(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ClustersViewModel.Selected) && Clusters.Selected is null) close();
    }

    public void Dispose()
    {
        Clusters.PropertyChanged -= Closed;
        Logs.Dispose();
    }
}
