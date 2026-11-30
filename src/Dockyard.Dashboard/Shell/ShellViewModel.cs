using System.Collections.ObjectModel;
using Avalonia.Threading;
using Dockyard.Dashboard.Features.Clusters;
using Dockyard.Dashboard.Features.Containers;
using Dockyard.Dashboard.Features.Resources;
using Dockyard.Dashboard.Store;
using Dockyard.Engine;
using Dockyard.Shared;

namespace Dockyard.Dashboard.Shell;

sealed class ShellViewModel : Observable
{
    public static string Version { get; } = "v" + (System.Reflection.Assembly.GetEntryAssembly()?
        .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
        .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion ?? "0.0.0").Split('+')[0];

    ContextWatcher? watcher;
    Section currentSection;
    string search = "";
    bool isSearchOpen;
    int hitIndex = -1;
    Dialog? dialog;

    public ShellViewModel(Features.Setup.ISetupSource? setup = null, ToolCheck? tools = null, Features.Setup.IRegistries? registries = null)
    {
        Tools = tools ?? new ToolCheck();
        SetupSource = setup ?? new Features.Setup.StubSetupSource();
        Containers = new ContainersViewModel(this, Session);
        // No tab of its own: clusters are rows in Containers, which shows these details and actions for them.
        Clusters = new ClustersViewModel(this, Session);
        Sections =
        [
            new Section("Containers", Containers, Section.Resource("IconContainers")),
            new Section("Images", new ImagesViewModel(this, Session), Section.Resource("IconImages")),
            new Section("Volumes", new VolumesViewModel(this, Session), Section.Resource("IconVolumes")),
            new Section("Networks", new NetworksViewModel(this, Session), Section.Resource("IconNetworks")),
            new Section("Builds", new Features.Builds.BuildsViewModel(this, Session), Section.Resource("IconBuilds")),
            new Section("Disk", new DiskViewModel(this, Session), Section.Resource("IconDisk")),
        ];
        ToolsPage = new Features.Setup.ToolsViewModel(SetupSource, this);
        SettingsPage = new Features.Setup.SettingsViewModel(SetupSource, this, ToolsPage, new Features.Setup.RegistriesViewModel(registries ?? new Features.Setup.Registries(), this),
            new Features.Setup.DomainsViewModel(SetupSource, this));
        Settings = new Section("Settings", SettingsPage, Section.Resource("IconSettings"));
        SettingsEntries = [Settings];
        currentSection = Sections[0];
        previousSection = currentSection;
        _ = Tools.Refresh();

        HasEngineSwitch = OperatingSystem.IsWindows() && DockerContext.Exists("linux") && DockerContext.Exists("win");
        SwitchLinuxCommand = new Command(() => { AskSwitch("linux"); return Task.CompletedTask; });
        SwitchWindowsCommand = new Command(() => { AskSwitch("win"); return Task.CompletedTask; });
        SettingsCommand = new Command(() =>
        {
            if (IsSettingsOpen) CurrentSection = previousSection;
            else ShowSection("Settings");
            return Task.CompletedTask;
        });
        OpenToolsCommand = new Command(() => { ShowSection("Tools"); return Task.CompletedTask; });
        OpenRegistriesCommand = new Command(() => { ShowSection("Registries"); return Task.CompletedTask; });
        ReportIssueCommand = new Command(() => { OpenUrl(Dockyard.Setup.IssueReport.Url("Dashboard", Version.TrimStart('v'))); return Task.CompletedTask; });
        StartEngineCommand = new Command(() => Session.EngineId is { } engine ? StartEngine(engine) : Task.CompletedTask);
        ShowActivityCommand = new Command(() => { ShowActivity(); return Task.CompletedTask; });
        if (!SetupSource.IsInstalled) OpenSetup();

        Session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(EngineSession.ContextName)) Raise(nameof(IsLinuxActive), nameof(IsWindowsActive));
            if (e.PropertyName == nameof(EngineSession.EngineId)) Raise(nameof(CanStartEngine));
            if (e.PropertyName == nameof(EngineSession.State)) Raise(nameof(ShowsEngineDown));
        };
    }

    // Every section is the engine's, so with it gone each says so and offers to start it, instead of looking empty.
    public bool ShowsEngineDown => Session.IsUnavailable && setup is null && Sections.Contains(currentSection);

    public static Avalonia.Input.KeyModifiers ShortcutModifier => OperatingSystem.IsMacOS() ? Avalonia.Input.KeyModifiers.Meta : Avalonia.Input.KeyModifiers.Control;
    public string SearchHint => OperatingSystem.IsMacOS() ? "Search containers, images…  (\u2318K)" : "Search containers, images…  (Ctrl+K)";
    public const string SearchName = "Search containers, Compose projects, images, volumes, networks and clusters";

    // Settings are not searched, so the box goes while they are open.
    public bool ShowsSearch => setup is null && !IsSettingsOpen;
    public bool ShowsEngineSwitch => HasEngineSwitch && setup is null;

    public EngineSession Session { get; } = new();
    public Features.Setup.ISetupSource SetupSource { get; }

    // Shown instead of the sections until Dockyard is installed.
    public Features.Setup.SetupViewModel? Setup { get => setup; set { if (Set(ref setup, value)) Raise(nameof(ShowsSetup), nameof(ShowsEngineDown), nameof(ShowsSearch), nameof(ShowsEngineSwitch)); } }
    public bool ShowsSetup => setup is not null;
    Features.Setup.SetupViewModel? setup;
    public ContainersViewModel Containers { get; }
    public IReadOnlyList<Section> Sections { get; }

    // Kept apart from the sections, at the foot of the sidebar, and reached from the gear as well: Tools is one of its tabs.
    public Section Settings { get; }
    public IReadOnlyList<Section> SettingsEntries { get; }

    // What each of the sidebar's two lists shows selected: a section, or Settings.
    public Section? SidebarSection { get => IsSettingsOpen ? null : currentSection; set { if (value is not null) CurrentSection = value; } }
    public Section? SettingsEntry { get => IsSettingsOpen ? Settings : null; set { if (value is not null) CurrentSection = value; } }
    public Features.Setup.SettingsViewModel SettingsPage { get; }
    public Features.Setup.ToolsViewModel ToolsPage { get; }
    public bool IsSettingsOpen => currentSection == Settings;
    Section previousSection;
    public ObservableCollection<Toast> Toasts { get; } = [];

    public void ShowSection(string title)
    {
        if (title.Equals("setup", StringComparison.OrdinalIgnoreCase))
        {
            OpenSetup();
            return;
        }
        if (title.Equals("tools", StringComparison.OrdinalIgnoreCase))
        {
            SettingsPage.ShowTools();
            CurrentSection = Settings;
            return;
        }
        if (title.Equals("registries", StringComparison.OrdinalIgnoreCase))
        {
            SettingsPage.ShowRegistries();
            CurrentSection = Settings;
            return;
        }
        if (Sections.Append(Settings).FirstOrDefault(s => s.Title.Equals(title, StringComparison.OrdinalIgnoreCase)) is { } section) CurrentSection = section;
    }

    public static string? InitialSection { get; set; }

    public Section CurrentSection
    {
        get => currentSection;
        set
        {
            var from = currentSection;
            if (value is null || !Set(ref currentSection, value)) return;
            if (from != Settings) previousSection = from;
            Raise(nameof(IsSettingsOpen), nameof(ShowsEngineDown), nameof(ShowsSearch), nameof(SidebarSection), nameof(SettingsEntry));
            ApplySearch();
            (value.Content as SectionViewModel)?.OnShown();
            if (value.Content is Features.Setup.SettingsViewModel settings)
            {
                settings.Load();
                if (settings.SelectedTab?.Content is Features.Setup.ToolsViewModel tools) _ = tools.Load();
            }
            _ = Tools.Current(TimeSpan.FromMinutes(1));
        }
    }

    public string Search
    {
        get => search;
        set
        {
            if (!Set(ref search, value ?? "")) return;
            ApplySearch();
            FindEverywhere();
        }
    }

    // What the search box finds in every section, under it; the section on screen is filtered as well.
    public ObservableCollection<SearchHit> Hits { get; } = [];
    public bool IsSearchOpen { get => isSearchOpen; set => Set(ref isSearchOpen, value); }
    public int HitIndex { get => hitIndex; set => Set(ref hitIndex, value); }
    public bool HasNoHits => Hits.Count == 0 && search.Trim().Length > 0;

    void FindEverywhere()
    {
        Hits.Clear();
        foreach (var hit in SearchHit.From(search, Sections)) Hits.Add(hit);
        HitIndex = Hits.ToList().FindIndex(h => h.IsSelectable);
        IsSearchOpen = search.Trim().Length > 0;
        Raise(nameof(HasNoHits));
    }

    // Headers are passed over.
    public void MoveHit(int by)
    {
        if (!Hits.Any(h => h.IsSelectable)) return;
        var i = Math.Max(HitIndex, 0);
        do i = (i + by + Hits.Count) % Hits.Count;
        while (!Hits[i].IsSelectable);
        HitIndex = i;
    }

    public ClustersViewModel Clusters { get; }

    public void Reveal(string sectionTitle, object row)
    {
        if (Sections.FirstOrDefault(s => s.Title == sectionTitle) is not { } section) return;
        CurrentSection = section;
        if (section.Content is ISearchable searchable) searchable.Reveal(row);
    }

    public void OpenHit(SearchHit? hit = null)
    {
        hit ??= HitIndex >= 0 && HitIndex < Hits.Count ? Hits[HitIndex] : null;
        if (hit is not { IsSelectable: true, Section: { } section, Row: { } row }) return;
        IsSearchOpen = false;
        Search = "";
        CurrentSection = section;
        if (section.Content is ISearchable searchable) searchable.Reveal(row);
    }

    public bool HasEngineSwitch { get; }
    public bool IsLinuxActive => Session.ContextName == "linux";
    public bool IsWindowsActive => Session.ContextName == "win";
    public bool CanStartEngine => Session.EngineId is not null;

    public Command SwitchLinuxCommand { get; }
    public Command SwitchWindowsCommand { get; }
    public Command SettingsCommand { get; }
    public Command OpenToolsCommand { get; }
    public Command OpenRegistriesCommand { get; }
    public Command ReportIssueCommand { get; }

    internal Action<string> OpenUrl { get; init; } = url =>
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { }
    };
    public Command StartEngineCommand { get; }
    public Command ShowActivityCommand { get; }

    public void ShowActivity()
    {
        Logs.Selected = Logs.Tabs[0];
        Activity.IsOpen = true;
    }

    public void Start()
    {
        watcher = new ContextWatcher(Session.Start);
        Session.Start();
        ShowHandedOver();
    }

    // Opened again by a step it handed over and closed for: what that step did.
    internal void ShowHandedOver()
    {
        if (SetupSource.TakeHandedOver() is not { } result) return;
        if (result.Ok) ShowInfo(result.Message);
        else ShowError(result.Message);
    }

    public void Stop()
    {
        watcher?.Dispose();
        Containers.Shutdown();
        Session.Stop();
    }

    public ActivityLog Activity { get; } = new();
    public ToolCheck Tools { get; }
    public LogPanel Logs => logs ??= new LogPanel(Activity);
    LogPanel? logs;

    public Dialog? Dialog { get => dialog; private set { if (Set(ref dialog, value)) Raise(nameof(HasDialog)); } }
    public bool HasDialog => dialog is not null;

    public void Open(Dialog next)
    {
        if (dialog is { IsWorking: true }) return;
        next.ShowError = ShowError;
        IDisposable? working = null;
        next.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Dialog.Progress) && next.Progress is { } step) Activity.Note(step);
            else if (e.PropertyName == nameof(Dialog.IsWorking))
            {
                if (next.IsWorking) working ??= Activity.Working(next.Title);
                else { working?.Dispose(); working = null; }
            }
        };
        next.Closed += () => working?.Dispose();
        next.Closed += () => { if (Dialog == next) Dialog = null; };
        Dialog = next;
    }

    public void AskSwitch(string engine)
    {
        if (Session.ContextName == engine) return;
        var name = EngineSwitch.Name(engine);
        Open(new Dialog($"Switch to {name} containers?", EngineSwitch.Message(engine, StopsOtherEngine()), "Switch",
            d => Switch(engine, d, TimeSpan.FromMinutes(5))));
    }

    // The setting is there only where there are two engines; elsewhere there is no other engine to stop.
    bool StopsOtherEngine()
    {
        try { return SetupSource.GetSetting(Dockyard.Setup.SettingDefinitions.StopOtherEngineOnSwitch) != Dockyard.Setup.SettingDefinitions.Off; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return true; }
    }

    // Done when the dashboard is connected to the engine the context now names.
    internal async Task Switch(string engine, Dialog dialog, TimeSpan timeout)
    {
        var name = EngineSwitch.Name(engine);
        dialog.Report($"Starting the {name} engine and switching the docker context…");
        var connected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Watch(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (Session.ContextName != engine) return;
            if (Session.IsConnected) connected.TrySetResult();
            else dialog.Report($"Connecting to the {name} engine…");
        }
        Session.PropertyChanged += Watch;
        try
        {
            await SetupSource.UseEngine(engine);
            Watch(null, new(nameof(EngineSession.State)));
            if (await Task.WhenAny(connected.Task, Task.Delay(timeout)) != connected.Task)
                throw new TimeoutException($"The {name} engine did not come up within {Math.Max(1, timeout.TotalMinutes):0} minutes. The activity log shows what Dockyard did.");
            ShowInfo($"Switched to {name} containers");
        }
        finally { Session.PropertyChanged -= Watch; }
    }

    internal async Task StartEngine(string engine)
    {
        using var working = Activity.Working($"Starting the {EngineSwitch.Name(engine)} engine");
        try
        {
            await SetupSource.StartEngine(engine);
            Session.Start();
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or IOException or TimeoutException) { ShowError(e.Message); }
    }

    // What the background duties report: warnings go to the activity, errors are shown as well.
    public void OnDuty(Dockyard.Setup.SetupProgress line)
    {
        if (line.Kind == Dockyard.Setup.SetupProgressKind.Error) ShowError(line.Line);
        else Activity.Note(line.Line, line.Kind == Dockyard.Setup.SetupProgressKind.Warning ? ActivityKind.Info : ActivityKind.Detail);
    }

    void OpenSetup()
    {
        if (Setup is not null) return;
        var setup = new Features.Setup.SetupViewModel(SetupSource, this);
        setup.Installed += () =>
        {
            Setup = null;
            ShowSection("Containers");
        };
        setup.Closed += () => Setup = null;
        Setup = setup;
    }

    public void ShowError(string message) => Show(new Toast(message, IsError: true));

    public void ShowInfo(string message) => Show(new Toast(message, IsError: false));

    // A failure stays until it is dismissed, the oldest giving way when more pile up; news goes by itself.
    void Show(Toast toast)
    {
        Activity.Note(toast.Message, toast.IsError ? ActivityKind.Error : ActivityKind.Info);
        Toasts.Add(toast);
        if (!toast.IsError) DispatcherTimer.RunOnce(() => Toasts.Remove(toast), TimeSpan.FromSeconds(6));
        else if (Toasts.Where(t => t.IsError).Skip(MaxErrorToasts).FirstOrDefault() is not null)
            Toasts.Remove(Toasts.First(t => t.IsError));
    }

    const int MaxErrorToasts = 3;

    public void DismissToast(Toast toast) => Toasts.Remove(toast);

    void ApplySearch()
    {
        if (CurrentSection.Content is ISearchable s) s.ApplySearch(Search);
    }
}
