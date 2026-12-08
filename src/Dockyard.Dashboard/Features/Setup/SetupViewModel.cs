using Dockyard.Dashboard.Common;
using Dockyard.Setup;

namespace Dockyard.Dashboard.Features.Setup;

// The first run: which components, where the tools come from and trusted HTTPS, then the setup itself, step by step.
sealed class SetupViewModel : Observable
{
    readonly ISetupSource source;
    readonly INotifier? notices;
    SetupRun? run;
    CancellationTokenSource? cancel;

    public SetupViewModel(ISetupSource source, INotifier? notices = null)
    {
        this.source = source;
        this.notices = notices;
        Groups = ComponentGroup.Of(source.Components().Select(r => new ComponentItem(r, r.Id == source.SelfId)));
        SettingItem Local(string key) =>
            new(source.SettingDefinitions.First(d => d.Key == key), source.GetSetting(key));
        Options = [Local(SettingDefinitions.Source), Local(SettingDefinitions.TrustedHttps),
            .. source.SettingDefinitions.Any(d => d.Key == SettingDefinitions.Shells) ? [Local(SettingDefinitions.Shells)] : Array.Empty<SettingItem>(),
            Local(SettingDefinitions.KubectlShell)];
        InstallCommand = new Command(Start, () => !IsRunning);
        TryAgainCommand = new Command(Start, () => !IsRunning);
        SkipCommand = new Command(() =>
        {
            if (Skippable is not { } item) return Task.CompletedTask;
            item.IsPicked = false;
            return Start();
        }, () => !IsRunning && Skippable is not null);
        BackCommand = new Command(() => { Run = null; return Task.CompletedTask; }, () => !IsRunning);
        CancelCommand = new Command(() => { cancel?.Cancel(); return Task.CompletedTask; }, () => IsRunning);
        CloseCommand = new Command(() => { Closed?.Invoke(); return Task.CompletedTask; }, () => CanClose && !IsRunning);
        ShowActivityCommand = new Command(() => { ActivityRequested?.Invoke(); return Task.CompletedTask; });
        foreach (var item in Items)
            item.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ComponentItem.IsPicked)) Raise(nameof(PickedText)); };
    }

    public IReadOnlyList<ComponentGroup> Groups { get; }
    public IReadOnlyList<SettingItem> Options { get; }
    public string Description => OperatingSystem.IsWindows()
        ? "Run Linux and Windows containers and local Kubernetes clusters on this PC. Dockyard adds the two engines, the docker command and the parts you pick below, and stays in the tray."
        : OperatingSystem.IsMacOS()
            ? "Run containers and local Kubernetes clusters on this Mac. Dockyard adds a small Linux VM that starts when you need it, the docker command and the parts you pick below, and stays in the menu bar."
            : "Run containers and local Kubernetes clusters on this computer. Dockyard adds Docker's own engine, started when you need it, the parts you pick below, and stays in the tray.";

    IEnumerable<ComponentItem> Items => Groups.SelectMany(g => g.Items);
    public string PickedText => $"{Items.Count(i => i.IsPicked)} of {Items.Count()} components. You can add or remove them later, in Settings › Updates & components.";

    public SetupRun? Run
    {
        get => run;
        private set { if (Set(ref run, value)) RaiseState(); }
    }

    void RaiseState() => Raise(nameof(ShowsChoices), nameof(ShowsRun), nameof(IsRunning), nameof(IsFailed), nameof(ShowsClose),
        nameof(FailureTitle), nameof(FailureAdvice), nameof(Skippable), nameof(SkipText), nameof(CanSkip));

    // A failure in words, with a way on that does not hit it again where there is one.
    public string? FailureTitle => run is { IsFailed: true } failed
        ? failed.FailedStep is { } step ? $"The setup stopped at “{step.Title}”" : "The setup did not finish"
        : null;

    public string? FailureAdvice => run is { IsFailed: true } failed ? Advice(failed.Error ?? "", Skippable) : null;

    // An optional component the failed step was adding: the setup can go on without it.
    public ComponentItem? Skippable => run?.FailedStep is { } step
        ? Items.FirstOrDefault(i => i.Row.Flag is not null && i.Row.RequiredBecause is null && step.Title == $"Adding {i.Row.Title}")
        : null;

    public bool CanSkip => Skippable is not null && !IsRunning;
    public string? SkipText => Skippable is { } item ? $"Set up without {item.Row.Title}" : null;
    public Command SkipCommand { get; }

    internal static string Advice(string error, ComponentItem? skippable)
    {
        bool Says(params string[] words) => words.Any(w => error.Contains(w, StringComparison.OrdinalIgnoreCase));
        var cause = Says("cancelled", "canceled") ? "You cancelled it. Try again picks up where it stopped."
            : Says("permission denied", "access is denied", "operation not permitted", "eacces")
                ? "Your account was not allowed to change a file this step needs. Give it access to that file, which the activity log names, then try again."
            : Says("timed out", "timeout", "could not resolve", "no such host", "network", "connection")
                ? "A download did not get through. Check your connection, then try again."
            : "The activity log says what went wrong. Try again if it was passing, such as a lost connection.";
        var other = skippable is { } item
            ? $" Or set up the rest without {item.Row.Title} and add it later, in Settings › Updates & components."
            : " Back lets you change what is installed.";
        return cause + other;
    }

    public bool ShowsChoices => run is null;
    public bool ShowsRun => run is not null;
    public bool IsRunning => run is { IsRunning: true };
    public bool IsFailed => run is { IsFailed: true };

    public Command InstallCommand { get; }
    public Command TryAgainCommand { get; }
    public Command BackCommand { get; }
    public Command CancelCommand { get; }

    // Opened on an installed Dockyard, as --section setup does, it can be left without running.
    public bool CanClose => source.IsInstalled;
    public bool ShowsClose => CanClose && !IsRunning;
    public Command CloseCommand { get; }
    public event Action? Closed;

    public Command ShowActivityCommand { get; }
    public event Action? ActivityRequested;

    // The setup is done and Dockyard is installed: the shell shows its sections.
    public event Action? Installed;

    async Task Start()
    {
        var picked = Items.Where(i => i.Row.Flag is not null).ToList();
        var request = SetupRequest.FromSettings(
            picked.Where(i => i.IsPicked).Select(i => i.Row.Flag!).ToList(),
            picked.Where(i => !i.IsPicked).Select(i => i.Row.Flag!).ToList(),
            Options.ToDictionary(o => o.Definition.Key, o => o.Value));
        var now = new SetupRun("Installing Dockyard", notices?.Activity);
        cancel = new CancellationTokenSource();
        Run = now;
        Refresh();
        using var working = notices?.Activity.Working("Setting up Dockyard");
        try
        {
            var code = await source.Setup(request, now, cancel.Token);
            now.Finish(code == 0 ? null : "The setup did not finish. The activity log says where it stopped.");
        }
        catch (OperationCanceledException) { now.Finish("The setup was cancelled."); }
        catch (Exception ex) { now.Finish(Failures.Explain(ex, "setup")); }
        RaiseState();
        Refresh();
        if (!now.IsFailed) Installed?.Invoke();
    }

    void Refresh()
    {
        InstallCommand.Refresh();
        TryAgainCommand.Refresh();
        SkipCommand.Refresh();
        BackCommand.Refresh();
        CancelCommand.Refresh();
        CloseCommand.Refresh();
    }
}
