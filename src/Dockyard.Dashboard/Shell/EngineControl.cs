using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Features.Setup;
using Dockyard.Dashboard.Store;
using Dockyard.Engine;
using Dockyard.Hosts;

namespace Dockyard.Dashboard.Shell;

// Starting the engine, and on Windows the switch between the Linux and the Windows engine.
sealed class EngineControl : Observable
{
    readonly EngineSession session;
    readonly ISetupSource setup;
    readonly INotifier notices;

    public EngineControl(EngineSession session, ISetupSource setup, INotifier notices)
    {
        this.session = session;
        this.setup = setup;
        this.notices = notices;
        HasEngineSwitch = OperatingSystem.IsWindows() && Enum.GetValues<EngineId>().All(e => EngineIds.Context(e) is { } context && DockerContext.Exists(context));
        SwitchLinuxCommand = new Command(() => { AskSwitch(EngineId.Linux); return Task.CompletedTask; });
        SwitchWindowsCommand = new Command(() => { AskSwitch(EngineId.Windows); return Task.CompletedTask; });
        StartEngineCommand = new Command(() => session.Engine is { } engine ? StartEngine(engine) : Task.CompletedTask);
        session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(EngineSession.Engine)) Raise(nameof(IsLinuxActive), nameof(IsWindowsActive), nameof(CanStartEngine));
        };
    }

    public bool HasEngineSwitch { get; }
    public bool IsLinuxActive => session.Engine == EngineId.Linux;
    public bool IsWindowsActive => session.Engine == EngineId.Windows;
    public bool CanStartEngine => session.Engine is not null;

    public Command SwitchLinuxCommand { get; }
    public Command SwitchWindowsCommand { get; }
    public Command StartEngineCommand { get; }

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
        try { return setup.GetSetting(Dockyard.Setup.SettingDefinitions.StopOtherEngineOnSwitch) != Dockyard.Setup.SettingDefinitions.Off; }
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
        finally { session.PropertyChanged -= Watch; }
    }

    internal async Task StartEngine(EngineId engine)
    {
        using var working = notices.Activity.Working($"Starting the {EngineSwitch.Name(engine)} engine");
        try
        {
            await setup.StartEngine(engine);
            session.Start();
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or IOException or TimeoutException) { notices.ShowError(Failures.Explain(e, "engine start")); }
    }
}
