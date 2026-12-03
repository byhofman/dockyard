using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Parts.Files;
using Dockyard.Dashboard.Parts.Terminals;
using Dockyard.Dashboard.Sections;
using Dockyard.Dashboard.Store;
using Dockyard.Engine;

namespace Dockyard.Dashboard.Features.Resources;

sealed class ImagesViewModel : SelectableSection<ImageRow>
{
    List<ImageSummary> images = [];
    List<ImageRow> all = [];
    FileBrowserViewModel? files;
    ImageScanViewModel? scan;
    int selectedTab;

    readonly INavigator navigator;
    readonly IClusterImages clusters;

    public ImagesViewModel(INotifier notices, INavigator navigator, EngineSession session, IClusterImages clusters) : base(notices, session)
    {
        this.navigator = navigator;
        this.clusters = clusters;
        PullCommand = new Command(() => { AskPull(); return Task.CompletedTask; });
        RemoveCommand = new Command(() => { AskRemove(Picked); return Task.CompletedTask; }, () => SelectionCount > 0);
        RemoveRowCommand = new Command<ImageRow>(row => { AskRemove([row]); return Task.CompletedTask; });
        RemoveUntaggedCommand = new Command(() => { AskRemoveUntagged(); return Task.CompletedTask; });
        TerminalCommand = new Command(() => OpenTerminal(Selected), () => Selected is not null);
        TerminalRowCommand = new Command<ImageRow>(OpenTerminal);
        LoadCommand = new Command(() => { Load(Picked); return Task.CompletedTask; }, () => CanLoad(Picked));
        ScanCommand = new Command(() => ScanImage(Selected), () => Selected is not null && !Session.IsWindowsEngine);
        OpenRegistriesCommand = new Command(() => { navigator.ShowSection(Dockyard.Shared.SectionId.Registries); return Task.CompletedTask; });
        session.Connected += () => _ = Reload();
        Usage.Changed += ApplyFilter;
        Sort.Changed += ApplyFilter;
        session.ResourceChanged += r => { if (r.Kind == RouteKind.Images) ScheduleReload(); };
        session.Containers.RowsChanged += Recompute;
    }

    public Command PullCommand { get; }
    public Command RemoveCommand { get; }
    public Command<ImageRow> RemoveRowCommand { get; }
    public Command RemoveUntaggedCommand { get; }
    public const int FilesTab = 1;
    public const int ScanTab = 2;

    // Details first; the files load only when their tab is picked, as reading an image starts a container of it.
    public int SelectedTab
    {
        get => selectedTab;
        set
        {
            if (!Set(ref selectedTab, value)) return;
            if (value == FilesTab && files is null) _ = OpenFiles();
        }
    }
    public Command TerminalCommand { get; }
    public Command<ImageRow> TerminalRowCommand { get; }
    public Command LoadCommand { get; }
    public bool CanLoadIntoCluster => clusters.RunningClusters.Count > 0;
    public FileBrowserViewModel? Files { get => files; private set { if (Set(ref files, value)) Raise(nameof(HasFiles)); } }
    public bool HasFiles => files is not null;
    public Command ScanCommand { get; }
    public Command OpenRegistriesCommand { get; }
    public ImageScanViewModel? Scan { get => scan; private set { if (Set(ref scan, value)) Raise(nameof(HasScan)); } }
    public bool HasScan => scan is not null;
    internal ImageScans Scans { get; set; } = new(ImageScans.DefaultFolder);

    protected override object Key(ImageRow row) => (row.Id, row.Reference);

    protected override void OnSelectionChanged(ImageRow? before)
    {
        RemoveCommand.Refresh();
        TerminalCommand.Refresh();
        LoadCommand.Refresh();
        ScanCommand.Refresh();
        // A reload makes new rows for the same images; only another image closes the files and shows its own scan.
        if (before?.Id == Selected?.Id) return;
        CloseFiles();
        Scan = Selected is { } image ? SavedScan(image) : null;
        if (SelectedTab == FilesTab) SelectedTab = 0;
    }

    public override Task Reload() => SafeReload(async c =>
    {
        images = await c.ListImagesAsync();
        Recompute();
    });

    void Recompute()
    {
        all = ImageUsage.Rows(images, Session.Containers.Items);
        Usage.Count(all.Select(r => r.InUse));
        Raise(nameof(CanLoadIntoCluster));
        LoadCommand.Refresh();
        ApplyFilter();
    }

    public UsageFilter Usage { get; } = new();
    protected override bool Shows(ImageRow row) => Usage.Shows(row.InUse);

    // By name with untagged images last, unless a column header says otherwise; usage, dates and sizes start from the most.
    public ListSort<ImageColumn> Sort { get; } = new("images", ImageColumn.Name, DashboardSettings.Current, c => c is not ImageColumn.Name);

    protected override IEnumerable<ImageRow> Ordered(IEnumerable<ImageRow> rows) => Sort.Order(rows, By, (a, b) =>
        a.IsDangling != b.IsDangling ? a.IsDangling.CompareTo(b.IsDangling)
        : RowOrder.Text(a.Reference, b.Reference) is var c and not 0 ? c : string.CompareOrdinal(a.Id, b.Id));

    static Comparison<ImageRow> By(ImageColumn column) => column switch
    {
        ImageColumn.Usage => (a, b) => a.UsedBy.Count.CompareTo(b.UsedBy.Count),
        ImageColumn.Created => (a, b) => a.Created.CompareTo(b.Created),
        ImageColumn.Size => (a, b) => a.Size.CompareTo(b.Size),
        _ => (a, b) => a.IsDangling || b.IsDangling ? 0 : RowOrder.Text(a.Reference, b.Reference),
    };
    protected override void ShowEverything() => Usage.Current = UsageFilter.Kind.All;

    protected override IEnumerable<ImageRow> All => all;

    protected override void EngineGone()
    {
        all = [];
        ApplyFilter();
    }

    public override string Summary => $"{Count(all.Count, "image", "images")}, {Format.Bytes(all.Sum(r => r.Size))}";
    protected override string?[] Words(ImageRow row) => [row.Reference, row.ShortId];
    protected override SearchResult Describe(ImageRow row) => new(row.Reference, $"{row.ShortId}  {row.SizeText}", row);

    // A container of the image that never starts, read-only and without a network, is what the archive API reads from;
    // it goes away with the view.
    async Task OpenFiles()
    {
        if (Selected is not { } image || Session.Client is not { } client) return;
        try
        {
            var holder = await client.CreateImageHolderAsync(image.Id);
            CloseFiles();
            Files = new FileBrowserViewModel(new ImageFileSource(client, holder, image.Size), Notices.ShowError);
        }
        catch (Exception e) when (e is DockerException or EngineUnavailableException)
        {
            SelectedTab = 0;
            Notices.ShowError($"{image.Reference}: {Failures.Explain(e, "image files")}");
        }
    }

    void CloseFiles()
    {
        files?.Dispose();
        Files = null;
    }

    Task OpenTerminal(ImageRow? image)
    {
        if (image is null || Session.Client is not { } client) return Task.CompletedTask;
        if (ExecCommand.FindTerminal() is not { } terminal)
        {
            Notices.ShowError("No terminal found. Set the TERMINAL environment variable to your terminal emulator.");
            return Task.CompletedTask;
        }
        return Run($"Opening a terminal in {image.Reference}", async () =>
        {
            if (await ImageTerminal.FindShellAsync(client, image.Id) is not { } shell)
            {
                Notices.ShowError($"{image.Reference} has no shell (neither /bin/bash nor /bin/sh), so a terminal has nothing to run. Files still shows what is in it.");
                return;
            }
            var id = await ImageTerminal.CreateAsync(client, image.Id, shell);
            try { ImageTerminalCommand(id, image.Reference, terminal).Start(); }
            catch
            {
                await client.RemoveContainerAsync(id, force: true);
                throw;
            }
        });
    }

    internal ProcessCommand ImageTerminalCommand(string id, string reference, TerminalApp terminal) =>
        ExecCommand.BuildImageTerminal(Session.CliContext, id, reference, terminal, DockerCli.Path());

    internal Func<IReadOnlyList<string>, Task<(int Exit, string Output, string Error)>> Docker { get; set; } = CliRunner.Output;

    async Task ScanImage(ImageRow? image)
    {
        if (image is null || Session.IsWindowsEngine) return;
        var context = Session.CliContext;
        var target = RemoveTarget(image);
        var scan = Selected?.Id == image.Id && Scan is { } shown ? shown : new ImageScanViewModel(image.Reference, navigator.OpenUrl);
        Scan = scan;
        SelectedTab = ScanTab;
        if (scan.IsScanning) return;
        scan.Start();
        try
        {
            var (exit, _, error) = await Docker(["--context", context, "volume", "inspect", VulnerabilityScanner.DatabaseVolume]);
            if (exit != 0) scan.Status = VulnerabilityScanner.FirstScanNote;
            (exit, _, error) = await Docker(VulnerabilityScanner.UpdateArgs(context));
            if (exit != 0)
            {
                scan.Fail($"Grype's vulnerability database could not be updated: {VulnerabilityScanner.Failure(error)}");
                return;
            }
            scan.Status = $"Scanning {image.Reference}…";
            (exit, var output, error) = await Docker(VulnerabilityScanner.ScanArgs(context, target));
            if (exit != 0) scan.Fail($"{image.Reference} could not be scanned: {VulnerabilityScanner.Failure(error)}");
            else
            {
                var report = VulnerabilityScanner.Parse(image.Reference, output);
                Scans.Save(image.Id, output);
                scan.Show(report, DateTimeOffset.UtcNow);
            }
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or FormatException or InvalidOperationException or System.ComponentModel.Win32Exception or KeyNotFoundException)
        {
            scan.Fail(Failures.Explain(e, "image scan"));
        }
    }

    ImageScanViewModel SavedScan(ImageRow image)
    {
        var scan = new ImageScanViewModel(image.Reference, navigator.OpenUrl);
        if (Scans.Load(image.Id, image.Reference) is { } saved) scan.Show(saved.Report, saved.At);
        return scan;
    }

    // A cluster has to run to take an image, and kind loads it by name, so an untagged one cannot go.
    bool CanLoad(IReadOnlyList<ImageRow> rows) => rows.Count > 0 && !Session.IsWindowsEngine && CanLoadIntoCluster;

    void Load(IReadOnlyList<ImageRow> rows)
    {
        if (rows.Any(r => r.IsDangling))
        {
            Notices.ShowError("An untagged image has no name to load it by: tag it first, such as docker tag <id> myapp:1.0.");
            return;
        }
        if (CanLoad(rows)) clusters.AskLoad([.. rows.Select(r => r.Reference)]);
    }

    // A tagged row removes that tag (and the image with its last one); an untagged row removes the image by its id.
    public static string RemoveTarget(ImageRow image) => image.IsDangling ? image.Id : image.Reference;

    void AskRemove(IReadOnlyList<ImageRow> rows)
    {
        if (rows.Count == 0) return;
        var title = rows.Count == 1 ? $"Remove {rows[0].Reference}?" : $"Remove {rows.Count} images?";
        var used = rows.Where(r => r.InUse).ToList();
        var lines = new List<string>
        {
            rows.Count == 1 ? $"{rows[0].Reference} ({rows[0].ShortId}, {rows[0].SizeText})." : string.Join(", ", rows.Take(6).Select(r => r.Reference)) + (rows.Count > 6 ? $" and {rows.Count - 6} more." : "."),
        };
        if (used.Count > 0) lines.Add($"{Count(used.Count, "of them is", "of them are")} used by containers; the engine refuses those unless they are forced and the containers are stopped.");
        if (Session.IsWindowsEngine) lines.Add("Windows images are large: removing one can take a minute or more.");
        Ask(title, string.Join(" ", lines), "Remove", d => d.ForEach(rows, "Removing", r => r.Reference,
                r => Client.RemoveImageAsync(RemoveTarget(r), force: d.Option)),
            option: "Force: also untag it everywhere and take it from stopped containers");
    }

    void AskRemoveUntagged()
    {
        var untagged = all.Where(r => r.IsDangling && !r.InUse).ToList();
        if (untagged.Count == 0)
        {
            Notices.ShowInfo("No untagged images to remove: every image without a tag is used by a container.");
            return;
        }
        Ask("Remove untagged images?", UntaggedMessage(untagged), "Remove", async d =>
        {
            d.Report("Removing untagged images…");
            var r = await Client.PruneImagesAsync(danglingOnly: true);
            Notices.ShowInfo($"Freed {Format.Bytes(r.SpaceReclaimed)}");
        });
    }

    internal static string UntaggedMessage(IReadOnlyList<ImageRow> untagged) =>
        $"Removes {Count(untagged.Count, "image", "images")} without a tag that no container uses ({Names(untagged.Select(r => r.ShortId).ToList())}), "
        + $"{Format.Bytes(untagged.Sum(r => r.Size))}. Tagged images stay.";

    void AskPull()
    {
        var field = new DialogField("Image", placeholder: "nginx:alpine, or registry/name:tag");
        Notices.Open(new Dialog("Pull an image", "From Docker Hub, or from a registry you are signed in to under Registries.", "Pull", Pull, fields: [field]));
    }

    async Task Pull(Dialog dialog)
    {
        var reference = dialog.Field("Image").Value;
        dialog.Report($"Pulling {reference}…");
        var progress = new Progress<PullProgress>(p =>
            dialog.Report($"{reference}: {p.Status}", p.TotalBytes > 0 ? 100.0 * p.CurrentBytes / p.TotalBytes : null));
        await Client.PullImageAsync(reference, progress);
        Notices.ShowInfo($"Pulled {reference}");
    }
}
