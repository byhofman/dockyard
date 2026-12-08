using Dockyard.Dashboard.Common;

namespace Dockyard.Dashboard.Features.Setup;

sealed class SetupStep(string title) : Observable
{
    SetupStepState state;

    public string Title { get; } = title;

    public SetupStepState State
    {
        get => state;
        set { if (Set(ref state, value)) Raise(nameof(IsToDo), nameof(IsRunning), nameof(IsDone), nameof(IsFailed), nameof(StateText), nameof(ShowsLatest)); }
    }

    public bool IsToDo => state == SetupStepState.ToDo;
    public bool IsRunning => state == SetupStepState.Running;
    public bool IsDone => state == SetupStepState.Done;
    public bool IsFailed => state == SetupStepState.Failed;
    // For screen readers, which see no icon.
    public string StateText => state switch
    {
        SetupStepState.Done => "Done",
        SetupStepState.Running => "Running",
        SetupStepState.Failed => "Failed",
        _ => "To do",
    };

    // What the running step is doing now, under its title, so a long step does not look stuck.
    public string? Latest { get => latest; set { if (Set(ref latest, value)) Raise(nameof(ShowsLatest)); } }
    public bool ShowsLatest => IsRunning && latest is not null;
    string? latest;
}
