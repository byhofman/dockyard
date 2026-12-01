using System.Collections.ObjectModel;
using Dockyard.Dashboard.Common;
using Dockyard.Setup;

namespace Dockyard.Dashboard.Features.Setup;

sealed class SetupStep : Observable
{
    SetupStepState state;
    bool isExpanded;

    public SetupStep(string title)
    {
        Title = title;
        ToggleCommand = new Command(() => { IsExpanded = !IsExpanded; return Task.CompletedTask; });
    }

    public string Title { get; }
    public Command ToggleCommand { get; }
    public string ToggleText => isExpanded ? "Hide what it printed" : "Show what it printed";
    public ObservableCollection<SetupProgress> Lines { get; } = [];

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

    public bool IsExpanded { get => isExpanded; set { if (Set(ref isExpanded, value)) Raise(nameof(ToggleText)); } }

    // What the running step is doing now, under its title, so a long step does not look stuck.
    public string? Latest { get => latest; set { if (Set(ref latest, value)) Raise(nameof(ShowsLatest)); } }
    public bool ShowsLatest => IsRunning && latest is not null;
    string? latest;
}
