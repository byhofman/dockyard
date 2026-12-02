using System.Collections.ObjectModel;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Sections;
using Dockyard.Dashboard.Store;

namespace Dockyard.Dashboard.Features.Builds;

// BuildKit's build history on the engine: every build with how it ended, and a build's steps with their time and logs.
sealed class BuildsViewModel : SelectableSection<BuildRecord>
{
    List<BuildRecord> all = [];
    BuildDetails? details;
    string? error;
    bool loadingSteps;

    readonly ToolCheck tools;

    public BuildsViewModel(INotifier notices, EngineSession session, ToolCheck tools) : base(notices, session)
    {
        this.tools = tools;
        RefreshCommand = new Command(Reload);
        RemoveCommand = new Command(() => { AskRemove(Picked); return Task.CompletedTask; }, () => SelectionCount > 0);
        RemoveRowCommand = new Command<BuildRecord>(b => { AskRemove([b]); return Task.CompletedTask; });
        session.Connected += () => _ = Reload();
        Sort.Changed += ApplyFilter;
        session.ResourceChanged += r => { if (r.Kind == RouteKind.Images) ScheduleReload(); };
        session.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(EngineSession.ContextName)) _ = Reload(); };
    }

    public Command RefreshCommand { get; }
    public Command RemoveCommand { get; }
    public Command<BuildRecord> RemoveRowCommand { get; }
    public ObservableCollection<StepRow> Steps { get; } = [];

    public bool LoadingSteps { get => loadingSteps; private set => Set(ref loadingSteps, value); }

    public string Hint =>
        Session.IsWindowsEngine ? "The Windows engine builds without BuildKit, which is what keeps a build history. Switch to Linux to see builds."
        : !tools.HasBuildx ? "The build history comes from Docker Buildx, which is not installed. Add it in Settings › Updates & components."
        : error is not null ? error
        : all.Count == 0 ? "No builds yet. Every docker build on this engine shows up here, with its steps and logs."
        : "";

    public bool HasHint => Hint.Length > 0;
    public string? Error => details?.Error;
    public bool HasError => Error is not null;
    public string? Location => details is { Context: { } c } ? details.Dockerfile is { } f ? $"{f} in {c}" : c : null;
    public bool HasLocation => Location is not null;

    string Context => Session.CliContext;

    internal Func<IReadOnlyList<string>, Task<(int Exit, string Output, string Error)>> Docker { get; set; } = CliRunner.Output;

    public override void OnShown() => _ = Reload();

    public override async Task Reload()
    {
        await tools.Current();
        if (Session.IsWindowsEngine || !Session.IsConnected || !tools.HasBuildx)
        {
            all = [];
            error = null;
        }
        else
        {
            try
            {
                var (exit, output, stderr) = await Docker(BuildHistory.ListArgs(Context));
                error = exit == 0 ? null : $"docker buildx history could not list the builds: {stderr.Trim()}";
                all = exit == 0 ? BuildHistory.ParseList(output) : [];
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                error = $"docker buildx is not available: {Failures.Explain(ex, "buildx")}";
                all = [];
            }
        }
        ApplyFilter();
        Raise(nameof(Hint), nameof(HasHint));
        if (Selected is { IsRunning: true } running) await LoadDetails(running);
    }

    protected override object Key(BuildRecord row) => row.Ref;
    protected override IEnumerable<BuildRecord> All => all;

    // Newest first, unless a column header says otherwise; how long builds took starts from the longest, running ones first.
    public ListSort<BuildColumn> Sort { get; } = new("builds", BuildColumn.Started, DashboardSettings.Current, c => c is not BuildColumn.Name);

    protected override IEnumerable<BuildRecord> Ordered(IEnumerable<BuildRecord> rows) => Sort.Order(rows, By, (a, b) =>
        b.Started.CompareTo(a.Started) is var c and not 0 ? c : string.CompareOrdinal(a.Ref, b.Ref));

    static Comparison<BuildRecord> By(BuildColumn column) => column switch
    {
        BuildColumn.Name => (a, b) => RowOrder.Text(a.Name, b.Name),
        BuildColumn.Took => (a, b) => Took(a).CompareTo(Took(b)),
        _ => (a, b) => a.Started.CompareTo(b.Started),
    };

    static TimeSpan Took(BuildRecord build) => build.IsRunning ? TimeSpan.MaxValue : build.Duration ?? TimeSpan.Zero;

    protected override void EngineGone()
    {
        all = [];
        ApplyFilter();
    }

    public override string Summary => all.Count(b => b.IsFailed) is > 0 and var failed
        ? $"{Count(all.Count, "build", "builds")}, {failed} failed" : Count(all.Count, "build", "builds");
    protected override string?[] Words(BuildRecord row) => [row.Name, row.Ref, row.StatusText];
    protected override SearchResult Describe(BuildRecord row) => new(row.Name, $"{row.StatusText}  {row.StartedText}", row);

    protected override void OnSelectionChanged(BuildRecord? before)
    {
        RemoveCommand.Refresh();
        if (Selected?.Ref == before?.Ref && Selected is not null) return;
        details = null;
        LoadingSteps = false;
        Steps.Clear();
        RaiseDetails();
        if (Selected is { } build) _ = LoadDetails(build);
    }

    async Task LoadDetails(BuildRecord build)
    {
        try
        {
            if (Steps.Count == 0) LoadingSteps = true;
            var inspecting = Docker(BuildHistory.InspectArgs(Context, build.Ref));
            var reading = Docker(BuildHistory.LogsArgs(Context, build.Ref));
            var (inspect, logs) = (await inspecting, await reading);
            if (Selected?.Ref != build.Ref) return;
            details = inspect.Exit == 0 ? BuildHistory.ParseDetails(inspect.Output) : new BuildDetails(null, null, inspect.Error.Trim());
            var steps = BuildHistory.ParseSteps(logs.Error + "\n" + logs.Output);
            var total = build.Duration?.TotalSeconds is > 0 and var t ? t : steps.Sum(s => s.Duration?.TotalSeconds ?? 0);
            Replace(Steps, steps.Select(s => new StepRow(s, total > 0 ? Math.Min(1, (s.Duration?.TotalSeconds ?? 0) / total) : 0)));
            RaiseDetails();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Notices.ShowError($"Could not read build {build.Name}: {Failures.Explain(ex, "build")}");
        }
        finally
        {
            if (Selected?.Ref == build.Ref) LoadingSteps = false;
        }
    }

    void RaiseDetails() => Raise(nameof(Error), nameof(HasError), nameof(Location), nameof(HasLocation));

    void AskRemove(IReadOnlyList<BuildRecord> builds)
    {
        if (builds.Count == 0) return;
        Ask(builds.Count == 1 ? $"Remove build {builds[0].Name} from the history?" : $"Remove {builds.Count} builds from the history?",
            "Only the record and its logs go; images it made stay.", "Remove",
            async d =>
            {
                // Removing a record raises no event, so the list is read again also when one of them failed.
                try
                {
                    await d.ForEach(builds, "Removing", b => b.Name, async b =>
                    {
                        var (exit, _, stderr) = await Docker(BuildHistory.RemoveArgs(Context, b.Ref));
                        if (exit != 0) throw new InvalidOperationException(stderr.Trim());
                    });
                }
                finally { await Reload(); }
            });
    }
}
