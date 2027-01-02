using System.Collections.ObjectModel;
using Dockyard.Core;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Features.Setup;
using Dockyard.Dashboard.Store;
using Dockyard.Hosts;
using Dockyard.Setup;

namespace Dockyard.Dashboard.Shell;

// The engine menu at the bottom right of the status bar: which engine the dashboard shows, a line per installed engine to
// switch to it, and starting and stopping each.
sealed class EngineControl : Observable
{
    readonly EngineSession session;
    readonly ISetupSource setup;
    readonly INotifier notices;
    readonly Action openEngines;
    readonly Action<IReadOnlyList<EngineLogFile>> openLogs;
    IReadOnlyList<EngineLogFile> logFiles = [];
    readonly HostOs host;
    static readonly TimeSpan RecoveryPoll = TimeSpan.FromSeconds(5);
    bool isMenuOpen;
    bool followingRecovery;
    string? reported;

    public EngineControl(EngineSession session, ISetupSource setup, INotifier notices, Action? openEngines = null, HostOs? host = null, Action<IReadOnlyList<EngineLogFile>>? openLogs = null)
    {
        this.session = session;
        this.setup = setup;
        this.notices = notices;
        this.openEngines = openEngines ?? (() => { });
        this.openLogs = openLogs ?? (_ => { });
        this.host = host ?? Parts.Files.HostFolder.Current;
        StartEngineCommand = new Command(() => session.Engine is { } engine ? StartEngine(engine) : Task.CompletedTask);
        ToggleMenuCommand = new Command(() => { IsMenuOpen = !IsMenuOpen; return Task.CompletedTask; });
        AddWindowsCommand = new Command(() =>
        {
            IsMenuOpen = false;
            this.openEngines();
            return Task.CompletedTask;
        });
        LogsCommand = new Command(() =>
        {
            IsMenuOpen = false;
            this.openLogs(logFiles);
            return Task.CompletedTask;
        });
        SyncLines();
        session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(EngineSession.Engine)) MarkActive();
            else if (e.PropertyName == nameof(EngineSession.State))
            {
                FollowSession();
                _ = FollowRecovery();
            }
            else if (e.PropertyName == nameof(EngineSession.Error)) RaiseView();
        };
    }

    public ObservableCollection<EngineLine> Lines { get; } = [];
    public bool HasChoice => Lines.Count > 1;
    public string MenuTitle => HasChoice ? "Engines" : "Engine";

    // A Windows engine can only be added on Windows: elsewhere the menu never mentions it.
    public bool ShowsAddWindows => host == HostOs.Windows && Lines.All(l => l.Engine != EngineId.Windows);

    public bool IsMenuOpen
    {
        get => isMenuOpen;
        set
        {
            if (!Set(ref isMenuOpen, value)) return;
            if (!value) return;
            logFiles = setup.EngineLogFiles();
            Raise(nameof(HasLogs));
            _ = Refresh();
        }
    }

    public EngineLine? Active => Lines.FirstOrDefault(l => l.Engine == session.Engine);

    public EngineRun ActiveRun => Active?.Run ?? session.State switch
    {
        SessionState.Connected => EngineRun.Running,
        SessionState.Unavailable => EngineRun.Stopped,
        _ => EngineRun.Checking,
    };
    public bool IsActiveRunning => ActiveRun == EngineRun.Running;
    public bool IsActiveBusy => ActiveRun is EngineRun.Starting or EngineRun.Stopping;

    public string ButtonText => session.Engine is { } engine ? $"{EngineSwitch.Name(engine)} engine" : "Docker engine";
    public Avalonia.Media.Geometry? ButtonIcon => session.Engine is { } engine ? EngineLine.IconOf(engine) : null;
    public string ButtonName => $"{ButtonText}, {EngineLine.StateWordOf(ActiveRun)}";
    public string ButtonTip => $"{ButtonText}: {EngineLine.StateWordOf(ActiveRun)}. " + (HasChoice ? "Switch engines, or start and stop them" : "Start or stop it");

    // What a section shows while the engine is down: it points to this menu.
    public string DownTitle => ActiveRun switch
    {
        EngineRun.Starting => $"Starting the {Active!.Name} engine…",
        EngineRun.Stopping => $"Stopping the {Active!.Name} engine…",
        EngineRun.Stopped when session.Engine is { } engine => $"The {EngineSwitch.Name(engine)} engine is stopped",
        _ => "The Docker engine is not running",
    };
    public string DownText => (ActiveRun == EngineRun.Stopped && Active?.Recovery is { } lost ? lost.Text + "." + Environment.NewLine + Environment.NewLine : "")
        + "Start it here, or from the engine menu at the bottom right."
        + (ActiveRun != EngineRun.Stopped && session.Error is { Length: > 0 } error ? Environment.NewLine + Environment.NewLine + error : "");
    public bool CanStartEngine => session.Engine is not null && !IsActiveBusy;

    public Command StartEngineCommand { get; }
    public Command ToggleMenuCommand { get; }
    public Command AddWindowsCommand { get; }
    public Command LogsCommand { get; }
    public bool HasLogs => logFiles.Count > 0;

    public void AskSwitch(EngineId engine)
    {
        if (session.Engine == engine) return;
        var name = EngineSwitch.Name(engine);
        notices.Open(new Dialog($"Switch to {name} containers?", EngineSwitch.Message(engine, StopsOtherEngine()), "Switch",
            d => Switch(engine, d, TimeSpan.FromMinutes(5))));
    }

    // The setting is there only where there are two engines; elsewhere there is no other engine to stop.
    bool StopsOtherEngine()
    {
        try { return setup.GetSetting(SettingDefinitions.StopOtherEngineOnSwitch) != SettingDefinitions.Off; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return true; }
    }

    // Done when the dashboard is connected to the engine the context now names.
    internal async Task Switch(EngineId engine, Dialog dialog, TimeSpan timeout)
    {
        var name = EngineSwitch.Name(engine);
        dialog.Report($"Starting the {name} engine and switching the docker context…");
        var connected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Watch(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (session.Engine != engine) return;
            if (session.IsConnected) connected.TrySetResult();
            else dialog.Report($"Connecting to the {name} engine…");
        }
        session.PropertyChanged += Watch;
        try
        {
            await setup.UseEngine(engine);
            Watch(null, new(nameof(EngineSession.State)));
            if (await Task.WhenAny(connected.Task, Task.Delay(timeout)) != connected.Task)
                throw new TimeoutException($"The {name} engine did not come up within {Math.Max(1, timeout.TotalMinutes):0} minutes. The activity log shows what Dockyard did.");
            notices.ShowInfo($"Switched to {name} containers");
        }
        finally
        {
            session.PropertyChanged -= Watch;
            _ = Refresh();
        }
    }

    internal Task StartEngine(EngineId engine) => Start(LineFor(engine));

    // Each engine's state as it reports it, and the engines installed meanwhile.
    public async Task Refresh()
    {
        SyncLines();
        foreach (var line in Lines.ToList())
        {
            if (line.IsBusy) continue;
            try
            {
                var status = await setup.EngineStatus(line.Engine);
                line.Show(status);
                Report(status);
            }
            catch (Exception e) when (e is InvalidOperationException or ArgumentException or IOException or TimeoutException) { }
        }
        FollowSession();
    }

    EngineLine LineFor(EngineId engine) => Lines.FirstOrDefault(l => l.Engine == engine) ?? NewLine(engine);

    EngineLine NewLine(EngineId engine)
    {
        var line = new EngineLine(engine, Select, Toggle);
        line.PropertyChanged += (_, _) => RaiseView();
        return line;
    }

    Task Select(EngineLine line)
    {
        IsMenuOpen = false;
        AskSwitch(line.Engine);
        return Task.CompletedTask;
    }

    Task Toggle(EngineLine line) => line.IsRunning ? Stop(line) : Start(line);

    async Task Start(EngineLine line)
    {
        if (line.IsBusy) return;
        line.Run = EngineRun.Starting;
        using var working = notices.Activity.Working($"Starting the {line.Name} engine");
        try
        {
            await setup.StartEngine(line.Engine);
            line.Run = EngineRun.Running;
            if (line.Engine == session.Engine) session.Start();
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or IOException or TimeoutException)
        {
            line.Run = EngineRun.Checking;
            notices.ShowError(Failures.Explain(e, "engine start"));
        }
        await Recount(line);
    }

    async Task Stop(EngineLine line)
    {
        if (line.IsBusy) return;
        line.Run = EngineRun.Stopping;
        using var working = notices.Activity.Working($"Stopping the {line.Name} engine");
        var shown = line.Engine == session.Engine;
        if (shown) session.Halt();
        try
        {
            await setup.StopEngine(line.Engine);
            line.Run = EngineRun.Stopped;
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or IOException or TimeoutException)
        {
            line.Run = EngineRun.Checking;
            notices.ShowError(Failures.Explain(e, "engine stop"));
        }
        if (shown) session.Start();
        await Recount(line);
    }

    // After a start the engine can take a moment to answer, so what it reports only adds its containers; a start or stop
    // that failed leaves the state to what the engine says.
    async Task Recount(EngineLine line)
    {
        try
        {
            var status = await setup.EngineStatus(line.Engine);
            if (line.Run == EngineRun.Checking) line.Show(status);
            else line.Count(status);
            Report(status);
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or IOException or TimeoutException) { }
    }

    // The active engine stopped by itself: dockyard-host starts it again, and while it does, what it says is followed.
    async Task FollowRecovery()
    {
        if (followingRecovery) return;
        followingRecovery = true;
        try
        {
            while (Active is { IsBusy: false } active)
            {
                EngineStatus status;
                try { status = await setup.EngineStatus(active.Engine); }
                catch (Exception e) when (e is InvalidOperationException or ArgumentException or IOException or TimeoutException) { return; }
                if (active.IsBusy) return;
                if (!status.Running && status.Recovery is { State: not RecoveryState.Restarted }) active.Run = EngineRun.Stopped;
                active.Lost(status.Recovery);
                Report(status);
                RaiseView();
                if (status.Running || status.Recovery?.State != RecoveryState.Starting) return;
                await Task.Delay(RecoveryPoll);
            }
        }
        finally { followingRecovery = false; }
    }

    // Once per event: the engine was started again, or could not be.
    void Report(EngineStatus status)
    {
        if (status.Recovery is not { State: RecoveryState.Restarted or RecoveryState.GaveUp } recovery || recovery.Text == reported) return;
        reported = recovery.Text;
        notices.Activity.Note(recovery.Text, recovery.State == RecoveryState.GaveUp ? ActivityKind.Error : ActivityKind.Info);
    }

    void SyncLines()
    {
        IReadOnlyList<EngineId> installed;
        try { installed = setup.InstalledEngines(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { return; }
        foreach (var gone in Lines.Where(l => !installed.Contains(l.Engine) && !l.IsBusy).ToList()) Lines.Remove(gone);
        for (var i = 0; i < installed.Count; i++)
        {
            var at = Lines.ToList().FindIndex(l => l.Engine == installed[i]);
            if (at < 0) Lines.Insert(Math.Min(i, Lines.Count), NewLine(installed[i]));
            else if (at != i && i < Lines.Count) Lines.Move(at, i);
        }
        foreach (var line in Lines) line.IsChoice = HasChoice;
        MarkActive();
    }

    void MarkActive()
    {
        foreach (var line in Lines) line.IsActive = line.Engine == session.Engine;
        FollowSession();
    }

    // The engine the dashboard shows answers or not as the session finds; a start or stop under way keeps its state.
    void FollowSession()
    {
        if (Active is { IsBusy: false } active)
        {
            if (session.IsConnected && !active.IsRunning)
            {
                active.Run = EngineRun.Running;
                _ = Recount(active);
            }
            else if (session.IsUnavailable) active.Run = EngineRun.Stopped;
        }
        RaiseView();
    }

    void RaiseView() => Raise(nameof(HasChoice), nameof(MenuTitle), nameof(ShowsAddWindows), nameof(Active), nameof(ActiveRun), nameof(IsActiveRunning),
        nameof(IsActiveBusy), nameof(ButtonText), nameof(ButtonIcon), nameof(ButtonName), nameof(ButtonTip), nameof(DownTitle), nameof(DownText), nameof(CanStartEngine));
}
