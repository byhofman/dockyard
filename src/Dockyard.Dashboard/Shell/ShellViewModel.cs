using System.Collections.ObjectModel;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Features.Clusters;
using Dockyard.Dashboard.Features.Containers;
using Dockyard.Dashboard.Features.Resources;
using Dockyard.Dashboard.Sections;
using Dockyard.Dashboard.Store;
using Dockyard.Shared;

namespace Dockyard.Dashboard.Shell;

// The window's sections, which one is shown, and the search over all of them.
sealed class ShellViewModel : Observable, INavigator
{
    public static string Version { get; } = "v" + AppVersion.Current;

    ContextWatcher? watcher;
    Section currentSection;
    string search = "";
    bool isSearchOpen;
    int hitIndex = -1;

    public ShellViewModel(Features.Setup.ISetupSource? setup = null, ToolCheck? tools = null, Features.Setup.IRegistries? registries = null, HostOs? host = null)
    {
        Tools = tools ?? new ToolCheck();
        SetupSource = setup ?? new Features.Setup.StubSetupSource();
        Engine = new EngineControl(Session, SetupSource, Notices, () => ShowSection(SectionId.Tools), host, files => Logs!.OpenFiles("engine-logs", "Engine logs", files));
        Logs = new LogPanel(Notices.Activity);
        // No tab of its own: clusters are rows in Containers, which shows these details and actions for them.
        Clusters = new ClustersViewModel(Notices, this, Session, SetupSource, Logs);
        Containers = new ContainersViewModel(Notices, this, Session, Tools, Logs, Clusters);
        var images = new ImagesViewModel(Notices, this, Session, Clusters);
        volumes = new VolumesViewModel(Notices, Session);
        Sections =
        [
            new Section(SectionId.Containers, "Containers", Containers, Section.Resource("IconContainers")),
            new Section(SectionId.Images, "Images", images, Section.Resource("IconImages")),
            new Section(SectionId.Volumes, "Volumes", volumes, Section.Resource("IconVolumes")),
            new Section(SectionId.Networks, "Networks", new NetworksViewModel(Notices, Session), Section.Resource("IconNetworks")),
            new Section(SectionId.Builds, "Builds", new Features.Builds.BuildsViewModel(Notices, Session, Tools), Section.Resource("IconBuilds")),
            new Section(SectionId.Disk, "Disk", new DiskViewModel(Notices, this, Session, images, volumes), Section.Resource("IconDisk")),
        ];
        Theme = new DashboardTheme(DashboardSettings.Current, Avalonia.Application.Current);
        ToolsPage = new Features.Setup.ToolsViewModel(SetupSource, Notices, Tools);
        SettingsPage = new Features.Setup.SettingsViewModel(SetupSource, Notices, ToolsPage, new Features.Setup.RegistriesViewModel(registries ?? new Features.Setup.Registries(), Notices),
            new Features.Setup.DomainsViewModel(SetupSource, Notices), Theme);
        Settings = new Section(SectionId.Settings, "Settings", SettingsPage, Section.Resource("IconSettings"));
        currentSection = Sections[0];
        previousSection = currentSection;
        _ = Tools.Refresh();

        SettingsCommand = new Command(() =>
        {
            if (IsSettingsOpen) CurrentSection = previousSection;
            else ShowSection(SectionId.Settings);
            return Task.CompletedTask;
        });
        OpenToolsCommand = new Command(() => { ShowSection(SectionId.Tools); return Task.CompletedTask; });
        ReportIssueCommand = new Command(() => { OpenUrl(Dockyard.Setup.IssueReport.Url("Dashboard", Version.TrimStart('v'))); return Task.CompletedTask; });
        ShowActivityCommand = new Command(() => { ShowActivity(); return Task.CompletedTask; });
        if (!SetupSource.IsInstalled) OpenSetup();

        Session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(EngineSession.State)) Raise(nameof(ShowsEngineDown));
        };
    }

    // Every section is the engine's, so with it gone each says so and offers to start it, instead of looking empty.
    public bool ShowsEngineDown => Session.IsUnavailable && setup is null && Sections.Contains(currentSection);

    public static Avalonia.Input.KeyModifiers ShortcutModifier => OperatingSystem.IsMacOS() ? Avalonia.Input.KeyModifiers.Meta : Avalonia.Input.KeyModifiers.Control;
    public string SearchHint => OperatingSystem.IsMacOS() ? "Search containers, images…  (⌘K)" : "Search containers, images…  (Ctrl+K)";
    public const string SearchName = "Search containers, Compose projects, images, volumes, networks and clusters";

    // Settings are not searched, so the box goes while they are open.
    public bool ShowsSearch => setup is null && !IsSettingsOpen;
    public bool ShowsEngineMenu => setup is null;

    public EngineSession Session { get; } = new();
    public Features.Setup.ISetupSource SetupSource { get; }
    public Notices Notices { get; } = new();
    public EngineControl Engine { get; }

    // Shown instead of the sections until Dockyard is installed.
    public Features.Setup.SetupViewModel? Setup { get => setup; set { if (Set(ref setup, value)) Raise(nameof(ShowsSetup), nameof(ShowsEngineDown), nameof(ShowsSearch), nameof(ShowsEngineMenu)); } }
    public bool ShowsSetup => setup is not null;
    Features.Setup.SetupViewModel? setup;
    public ContainersViewModel Containers { get; }
    public ClustersViewModel Clusters { get; }
    public IReadOnlyList<Section> Sections { get; }

    // Not one of the sections: the gear in the title row opens it. Tools is one of its tabs.
    public Section Settings { get; }

    // Nothing is selected in the sidebar while Settings are open.
    public Section? SidebarSection { get => IsSettingsOpen ? null : currentSection; set { if (value is not null) CurrentSection = value; } }
    public DashboardTheme Theme { get; }
    public Features.Setup.SettingsViewModel SettingsPage { get; }
    public Features.Setup.ToolsViewModel ToolsPage { get; }
    public bool IsSettingsOpen => currentSection == Settings;
    Section previousSection;

    public void ShowSection(SectionId id)
    {
        switch (id)
        {
            case SectionId.Setup:
                OpenSetup();
                return;
            case SectionId.Tools:
                SettingsPage.ShowTools();
                CurrentSection = Settings;
                return;
            case SectionId.Registries:
                SettingsPage.ShowRegistries();
                CurrentSection = Settings;
                return;
            default:
                CurrentSection = Sections.Append(Settings).Single(s => s.Id == id);
                return;
        }
    }

    public bool IsShown(object section) => CurrentSection.Content == section;

    readonly VolumesViewModel volumes;

    public Task<bool> OpenVolume(string name)
    {
        ShowSection(SectionId.Volumes);
        return volumes.ShowFiles(name);
    }

    public static SectionId? InitialSection { get; set; }

    public Section CurrentSection
    {
        get => currentSection;
        set
        {
            var from = currentSection;
            if (value is null || !Set(ref currentSection, value)) return;
            if (from != Settings) previousSection = from;
            Raise(nameof(IsSettingsOpen), nameof(ShowsEngineDown), nameof(ShowsSearch), nameof(SidebarSection));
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

    public Command SettingsCommand { get; }
    public Command OpenToolsCommand { get; }
    public Command ReportIssueCommand { get; }

    public void OpenUrl(string url) => UrlOpener(url);

    internal Action<string> UrlOpener { get; init; } = url =>
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { }
    };
    public Command ShowActivityCommand { get; }

    public void ShowActivity() => Logs.ShowActivity();

    public void Start()
    {
        watcher = new ContextWatcher(Session.Start);
        Session.Start();
        ShowHandedOver();
    }

    // Opened again by a step it handed over and closed for: what that step did, where it was started.
    internal void ShowHandedOver()
    {
        if (SetupSource.TakeHandedOver() is not { } result) return;
        ShowSection(SectionId.Tools);
        if (result.Ok) Notices.ShowInfo(result.Message);
        else Notices.ShowError(result.Message);
    }

    public void Stop()
    {
        watcher?.Dispose();
        Containers.Shutdown();
        Session.Stop();
    }

    public ToolCheck Tools { get; }
    public LogPanel Logs { get; }

    // What the background duties report: warnings go to the activity, errors are shown as well.
    public void OnDuty(Dockyard.Setup.SetupProgress line)
    {
        if (line.Kind == Dockyard.Setup.SetupProgressKind.Error) Notices.ShowError(line.Line);
        else Notices.Activity.Note(line.Line, line.Kind == Dockyard.Setup.SetupProgressKind.Warning ? ActivityKind.Info : ActivityKind.Detail);
    }

    void OpenSetup()
    {
        if (Setup is not null) return;
        var setup = new Features.Setup.SetupViewModel(SetupSource, Notices);
        setup.Installed += () =>
        {
            Setup = null;
            ShowSection(SectionId.Containers);
        };
        setup.Closed += () => Setup = null;
        setup.ActivityRequested += ShowActivity;
        Setup = setup;
    }

    void ApplySearch()
    {
        if (CurrentSection.Content is ISearchable s) s.ApplySearch(Search);
    }
}
