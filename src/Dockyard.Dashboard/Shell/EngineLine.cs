using Dockyard.Core;
using Dockyard.Dashboard.Common;
using Dockyard.Hosts;
using Dockyard.Setup;

namespace Dockyard.Dashboard.Shell;

// One installed engine in the status bar's engine menu: its state, and switching to, starting and stopping it.
sealed class EngineLine : Observable
{
    EngineRun run = EngineRun.Checking;
    bool isActive;
    bool isChoice;
    int? containers;
    int? runningContainers;
    EngineRecovery? recovery;

    public EngineLine(EngineId engine, Func<EngineLine, Task> select, Func<EngineLine, Task> toggle)
    {
        Engine = engine;
        SelectCommand = new Command(() => select(this));
        ToggleCommand = new Command(() => toggle(this), () => CanStart || CanStop);
    }

    public EngineId Engine { get; }
    public string Name => EngineSwitch.Name(Engine);
    public string Title => $"{Name} containers";
    public Avalonia.Media.Geometry? Icon => IconOf(Engine);

    public static Avalonia.Media.Geometry? IconOf(EngineId engine) => Section.Resource(engine == EngineId.Windows ? "IconWindows" : "IconLinux");

    public bool IsActive { get => isActive; set { if (Set(ref isActive, value)) Raise(nameof(StateText), nameof(IsPicked), nameof(AutomationName)); } }

    // There is another engine to switch to, so this line is one of a group of choices.
    public bool IsChoice { get => isChoice; set { if (Set(ref isChoice, value)) Raise(nameof(StateText), nameof(IsPicked), nameof(AutomationName)); } }
    public bool IsPicked => isActive && isChoice;

    public EngineRun Run
    {
        get => run;
        set
        {
            if (!Set(ref run, value)) return;
            if (value != EngineRun.Running) containers = runningContainers = null;
            if (value != EngineRun.Stopped) recovery = null;
            Raise(nameof(IsRunning), nameof(IsBusy), nameof(CanStart), nameof(CanStop), nameof(ActionText), nameof(ActionName), nameof(StateText), nameof(StateWord), nameof(AutomationName));
            ToggleCommand.Refresh();
        }
    }

    public bool IsRunning => run == EngineRun.Running;
    public bool IsBusy => run is EngineRun.Starting or EngineRun.Stopping;
    public bool CanStart => run == EngineRun.Stopped;
    public bool CanStop => run == EngineRun.Running;

    public string ActionText => run switch
    {
        EngineRun.Running => "Stop",
        EngineRun.Starting => "Starting",
        EngineRun.Stopping => "Stopping",
        _ => "Start",
    };
    public string ActionName => $"{ActionText} the {Name} engine";

    public string StateWord => StateWordOf(run);

    public static string StateWordOf(EngineRun run) => run switch
    {
        EngineRun.Running => "running",
        EngineRun.Stopped => "stopped",
        EngineRun.Starting => "starting",
        EngineRun.Stopping => "stopping",
        _ => "checking",
    };

    public string StateText => run switch
    {
        EngineRun.Running when containers is { } all => $"Running · {all} {(all == 1 ? "container" : "containers")}, {runningContainers ?? 0} running",
        EngineRun.Running => "Running",
        EngineRun.Stopped when recovery is { State: RecoveryState.Starting } => "Stopped by itself · starting it again",
        EngineRun.Stopped when recovery is { State: RecoveryState.GaveUp } => "Stopped by itself · did not start again",
        EngineRun.Stopped when recovery is { State: RecoveryState.Unhealthy } => "Not answering · restarted if it stays that way",
        EngineRun.Stopped when isChoice && !isActive => "Stopped · starts when you switch to it",
        EngineRun.Stopped => "Stopped",
        EngineRun.Starting => "Starting…",
        EngineRun.Stopping => "Stopping…",
        _ => "Checking…",
    };

    public string AutomationName => $"{Title}, {StateText}";

    public Command SelectCommand { get; }
    public Command ToggleCommand { get; }

    // What the engine itself reports; a start or a stop under way keeps its state until it ends.
    public void Show(EngineStatus status)
    {
        if (IsBusy) return;
        Run = status.Running ? EngineRun.Running : EngineRun.Stopped;
        Lost(status.Recovery);
        Count(status);
    }

    // What dockyard-host is doing about this engine having stopped by itself; null once it runs, or after it ran again.
    public EngineRecovery? Recovery => recovery;

    public void Lost(EngineRecovery? found)
    {
        var now = run == EngineRun.Stopped && found is { State: not RecoveryState.Restarted } ? found : null;
        if (now == recovery) return;
        recovery = now;
        Raise(nameof(Recovery), nameof(StateText), nameof(AutomationName));
    }

    public void Count(EngineStatus status)
    {
        if (!status.Running || run != EngineRun.Running) return;
        containers = status.Containers;
        runningContainers = status.RunningContainers;
        Raise(nameof(StateText), nameof(AutomationName));
    }
}
