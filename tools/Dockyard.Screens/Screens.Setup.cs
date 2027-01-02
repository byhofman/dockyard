using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Controls;
using Dockyard.Dashboard.Features.Setup;
using Dockyard.Dashboard.Shell;
using Dockyard.Dashboard.Store;
using Dockyard.Setup;
using Dockyard.Shared;
using Dockyard.Dashboard;
using Dockyard.Dashboard.Tests;
using static Dockyard.Dashboard.Tests.Fictive;

namespace Dockyard.Screens;

// Setup, Tools and Settings in the real window over a fictive Mac: the catalog's groups, two updates, tools from Homebrew
// next to Dockyard's own, and required rows. Each in light and dark, at the window's default and its minimum size.
static partial class Screens
{
    const string DaemonJson = "{\n  \"dns\": [\"192.168.64.1\"],\n  \"log-driver\": \"json-file\",\n  \"log-opts\": { \"max-size\": \"10m\", \"max-file\": \"3\" },\n  \"features\": { \"containerd-snapshotter\": true }\n}\n";

    // Every run reports the given lines and then either hangs, which holds the screen in its running state, or ends.
    sealed class ShotRegistries : IRegistries
    {
        public Task<IReadOnlyList<RegistryLogin>> List() => Task.FromResult<IReadOnlyList<RegistryLogin>>(
            [new(Registries.DockerHub, "someone"), new("ghcr.io", "octocat"), new("myregistry.azurecr.io", null)]);
        public Task Login(string? server, string username, string password) => Task.CompletedTask;
        public Task Logout(string server) => Task.CompletedTask;
    }

    sealed class FakeSetup(bool installed, bool windows = false) : ISetupSource
    {
        readonly Dictionary<string, string> values = new()
        {
            [global::Dockyard.Setup.SettingDefinitions.ContainerDomains] = global::Dockyard.Setup.SettingDefinitions.On,
            [global::Dockyard.Setup.SettingDefinitions.TrustedHttps] = global::Dockyard.Setup.SettingDefinitions.Off,
            [global::Dockyard.Setup.SettingDefinitions.StartEngineAtLogon] = global::Dockyard.Setup.SettingDefinitions.On,
            [global::Dockyard.Setup.SettingDefinitions.KubectlShell] = global::Dockyard.Setup.SettingDefinitions.On,
            [global::Dockyard.Setup.SettingDefinitions.Source] = "package-manager",
        };

        public IReadOnlyList<SetupProgress> Lines { get; init; } = [];
        public bool Fails { get; init; }
        public bool ChecksFail { get; init; }

        public bool IsInstalled => installed;
        public string SelfId => "DockyardCli";
        // This computer's: a Mac's on the machine the prototype is made on.
        public IReadOnlyList<SettingDefinition> SettingDefinitions => global::Dockyard.Setup.SettingDefinitions.All;
        public IReadOnlyList<ComponentRow> Components() => (windows ? WindowsRows() : MacRows(installed)).Select(r => !ChecksFail ? r : r.Id switch
        {
            "DockerCli" => r with { CanUpdate = false, WaitsUntil = new DateTime(2027, 1, 5, 0, 0, 0, DateTimeKind.Utc) },
            "Compose" => r with { Newest = null, CanUpdate = false, CheckError = "Could not reach github.com. Check the connection and try again." },
            _ => r,
        }).ToList();
        public Task<IReadOnlyList<ComponentRow>> ComponentsAsync(CancellationToken ct) => Task.FromResult(Components());
        public string GetSetting(string key) => key.StartsWith(global::Dockyard.Setup.SettingDefinitions.EngineFilePrefix, StringComparison.Ordinal) ? DaemonJson : values.GetValueOrDefault(key, global::Dockyard.Setup.SettingDefinitions.Off);

        async Task<int> Play(IProgress<SetupProgress> progress)
        {
            foreach (var line in Lines) progress.Report(line);
            if (Fails) return DockyardSetup.Failed;
            await new TaskCompletionSource().Task;
            return DockyardSetup.Ok;
        }

        public Task SetSetting(string key, string value, IProgress<SetupProgress> progress) => Play(progress);
        public Task<int> Setup(SetupRequest request, IProgress<SetupProgress> progress, CancellationToken ct) => Play(progress);
        public Task Add(string id, IProgress<SetupProgress> progress) => Play(progress);
        public Task Remove(string id, bool removeData, IProgress<SetupProgress> progress) => Play(progress);
        public Task Update(IReadOnlyList<string>? ids, IProgress<SetupProgress> progress) => Play(progress);
        public IReadOnlyList<string> KeepableOnUninstall => ["LinuxEngine", "DockerCli", "Compose", "Buildx", "Kind", "Kubectl", "Helm"];
        public Task Uninstall(bool removeData, IReadOnlyCollection<string> keep, IProgress<SetupProgress> progress) => Play(progress);
        public Task Import(IProgress<SetupProgress> progress) => Play(progress);
        public Task StartEngine(EngineId engine) => Task.CompletedTask;
        public Task StopEngine(EngineId engine) => Task.CompletedTask;
        public IReadOnlyList<EngineId> InstalledEngines() => windows ? [EngineId.Linux, EngineId.Windows] : [EngineId.Linux];
        public Task<EngineStatus> EngineStatus(EngineId engine) => Task.FromResult(new EngineStatus(true, "28.5.1", windows ? "linux/amd64" : "linux/arm64", 7, 3));
        public Task UseEngine(EngineId engine) => Task.CompletedTask;
        public Task<string> ClusterCa(string cluster) => Task.FromResult("");
        public Task PushClusterWants() => Task.CompletedTask;
    }

    static SetupProgress Info(string line) => new(line);
    static SetupProgress Cmd(string line) => new(line, SetupProgressKind.Command);

    // A Mac's install as the facade reports it: MacHost's phases, then each change, then starting up.
    static readonly string[] MacPhases = ["Dockyard", "docker and the Kubernetes tools", "Commands and container domains for this Mac", "The Linux VM"];

    static SetupProgress[] MacInstall(string[] plan) =>
    [
        new(plan[0], Step: 1, Steps: plan.Length) { Plan = plan },
        Info("Installed /Users/me/Applications/Dockyard.app"),
        new(plan[1], Step: 2, Steps: plan.Length),
        Info("The tools come from Homebrew"),
        Cmd("brew install docker docker-compose docker-buildx kind kubectl"),
        Info("Installed /opt/homebrew/bin/docker (28.5.1)"),
        new(plan[2], Step: 3, Steps: plan.Length),
        Info("Administrator step: adding docker, kind, kubectl and helm to the PATH through /usr/local/bin"),
        new(plan[3], Step: 4, Steps: plan.Length),
        Info("Downloading the Linux engine image (212 MB)"),
    ];

    // A new Mac, in the middle of the VM.
    static readonly SetupProgress[] FirstRun = MacInstall([.. MacPhases, "Starting up"]);

    // Opened again on an installed Dockyard with Helm picked and Buildx left out: the install is brought up to date, then
    // each change is a step of its own.
    static readonly string[] Plan = [.. MacPhases, "Adding Helm", "Removing Docker Buildx", "Starting up"];

    static readonly SetupProgress[] Rerun =
    [
        .. MacInstall(Plan),
        Info("Docker context 'dockyard' → unix:///Users/me/.dockyard/run/docker.sock"),
        new("Adding Helm", Step: 5, Steps: Plan.Length),
        Cmd("brew install helm"),
        Info("==> Fetching helm 3.19.2"),
    ];

    static readonly SetupProgress[] FailedRerun =
    [
        .. Rerun,
        new("Warning: helm 3.19.2 is already downloaded", SetupProgressKind.Warning),
        new("brew install helm failed (exit code 1): Error: Permission denied @ apply2files - /opt/homebrew/share/zsh/site-functions/_helm", SetupProgressKind.Error),
    ];

    public static readonly string[] SetupNames =
    [
        "setup-before", "setup-reopened", "setup-first-run", "setup-installing", "setup-error",
        "tools-default", "tools-focus", "tools-updating", "tools-remove", "tools-uninstall", "tools-windows", "tools-version", "tools-hold", "tools-no-version", "tools-held", "tools-checks",
        "settings-default", "settings-approving", "settings-engine-file", "settings-registries", "settings-login",
    ];

    static readonly (string Name, double Width, double Height)[] Sizes = [("default", 1240, 760), ("minimum", 720, 480)];

    public static void RenderSetup(string screen, string folder)
    {
        var app = Application.Current!;
        try
        {
            foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
                foreach (var size in Sizes)
                {
                    app.RequestedThemeVariant = theme;
                    Render(screen, $"{screen}-{theme.Key.ToString()!.ToLowerInvariant()}-{size.Name}", size.Width, size.Height, folder);
                }
        }
        finally { app.RequestedThemeVariant = ThemeVariant.Default; }
    }

    static void Render(string screen, string file, double width, double height, string folder)
    {
        var (kind, state) = (screen[..screen.IndexOf('-')], screen[(screen.IndexOf('-') + 1)..]);
        var windows = state is "windows" or "hold" or "held" || (kind != "setup" && OnWindows);
        var fake = new FakeSetup(installed: kind != "setup" || state is "reopened" or "installing" or "error", windows: windows)
        {
            Lines = state switch
            {
                "first-run" => FirstRun,
                "installing" => Rerun,
                "error" => FailedRerun,
                "updating" when windows => [new("Updating Docker CLI", Step: 1, Steps: 1), Info("Docker CLI: winget install --scope machine Docker.DockerCLI")],
                "updating" => [new("Updating Docker CLI", Step: 1, Steps: 1), Cmd("brew upgrade docker"), Info("==> Fetching docker 29.0.2"), Info("==> Pouring docker--29.0.2.arm64_tahoe.bottle.tar.gz")],
                _ => [],
            },
            Fails = state == "error",
            ChecksFail = state == "checks",
        };
        var shell = TestShell.New(fake, registries: new ShotRegistries(), host: windows ? HostOs.Windows : null);
        if (windows) Set(shell.Session, "contextName", "linux");
        SetProperty(shell.Session, nameof(EngineSession.State), SessionState.Connected);
        if (kind == "setup") shell.Setup = new SetupViewModel(fake, shell.Notices);
        else shell.ShowSection(DashboardPipe.Section(kind)!.Value);

        // The top row as the title bar. Headless draws neither macOS's traffic lights nor Windows' caption buttons, so their
        // place in the row stays empty in the shots.
        var window = new MainWindow(WindowChrome.For(windows ? HostOs.Windows : HostOs.MacOS)) { DataContext = shell, Width = width, Height = height };
        Show(window);
        Dispatcher.UIThread.RunJobs();

        switch (screen)
        {
            case "setup-first-run" or "setup-installing" or "setup-error":
                shell.Setup!.InstallCommand.Execute(null);
                break;
            case "tools-focus":
                var compose = window.GetVisualDescendants().OfType<ComponentRowView>().First(r => r.Title == "Docker Compose");
                compose.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == "Remove").Focus(Avalonia.Input.NavigationMethod.Tab);
                break;
            case "tools-remove":
                var kindTools = shell.ToolsPage;
                kindTools.RemoveCommand.Execute(kindTools.Groups.SelectMany(g => g.Items).First(i => i.Row.Id == "Kind"));
                break;
            case "tools-held":
                window.GetVisualDescendants().OfType<ComponentRowView>().First(r => r.Title == "Helm").BringIntoView();
                break;
            case "tools-version" or "tools-hold" or "tools-no-version":
                var versions = shell.ToolsPage;
                versions.HoldCommand.Execute(versions.Groups.SelectMany(g => g.Items).First(i => i.Row.Id == (screen switch { "tools-version" => "Dashboard", "tools-hold" => "Kubectl", _ => "LinuxEngine" })));
                break;
            case "tools-updating":
                var tools = shell.ToolsPage;
                tools.UpdateCommand.Execute(tools.Groups.SelectMany(g => g.Items).First(i => i.Row.Id == "DockerCli"));
                break;
            case "tools-uninstall":
                var self = shell.ToolsPage;
                self.UninstallCommand.Execute(null);
                break;
            case "settings-approving":
                ((SettingsViewModel)shell.CurrentSection.Content).Items.First(i => i.Definition.Key == SettingDefinitions.TrustedHttps).Value = SettingDefinitions.On;
                break;
            case "settings-engine-file":
                ((SettingsViewModel)shell.CurrentSection.Content).Items.First(i => i.Definition.Kind == SettingKind.EngineFile).EditCommand.Execute(null);
                break;
            case "settings-registries" or "settings-login":
                var settings = (SettingsViewModel)shell.CurrentSection.Content;
                settings.SelectedTab = settings.Tabs.First(t => t.Content is RegistriesViewModel);
                Dispatcher.UIThread.RunJobs();
                if (state == "login") ((RegistriesViewModel)settings.SelectedTab.Content).LoginCommand.Execute(null);
                break;
        }
        // Lets transitions, such as a switch's knob moving across, run to their end.
        for (var i = 0; i < 3; i++)
        {
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(80);
        }

        if (!window.GetVisualDescendants().OfType<Control>().Any(c => c is ComponentRowView or SettingRow)) throw new InvalidOperationException($"{screen} drew none of its rows");
        window.CaptureRenderedFrame()?.Save(Path.Combine(folder, file + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        window.Close();
    }
}
