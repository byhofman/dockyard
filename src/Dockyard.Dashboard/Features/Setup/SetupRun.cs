using System.Collections.ObjectModel;
using Dockyard.Dashboard.Common;
using Dockyard.Setup;

namespace Dockyard.Dashboard.Features.Setup;

// One run of the facade as a screen shows it: its numbered steps as a checklist, the step at hand and how it ended. What
// the run writes goes to the activity log, never to the screen.
sealed class SetupRun(string heading, ActivityLog? activity = null) : Observable, IProgress<SetupProgress>
{
    string heading = heading;
    int? step, steps;
    string? error;
    bool isRunning = true;

    public ObservableCollection<SetupStep> Checklist { get; } = [];
    public string Heading { get => heading; private set => Set(ref heading, value); }
    public int? Step { get => step; private set => Set(ref step, value); }
    public int? Steps { get => steps; private set => Set(ref steps, value); }
    public string? Error { get => error; private set { if (Set(ref error, value)) Raise(nameof(IsFailed)); } }
    public bool IsFailed => error is not null;
    public bool IsRunning { get => isRunning; private set { if (Set(ref isRunning, value)) Raise(nameof(StatusText)); } }

    public string? StatusText => Step is { } at && Steps is { } of && of > 1
        ? IsFailed ? $"Stopped at step {at} of {of}" : IsRunning ? $"Step {at} of {of}" : $"{of} of {of} steps"
        : IsFailed ? "Stopped" : null;

    // The bar stands halfway into the current step, so step 1 of 7 does not look like nothing has happened.
    public double Percent => Step is { } at && Steps is { } of && of > 1 ? (at - 0.5) / of * 100 : 0;
    public bool IsIndeterminate => Steps is not > 1;

    readonly SortedDictionary<int, SetupStep> numbered = new();

    void Add(int number, string title)
    {
        var row = new SetupStep(title);
        numbered[number] = row;
        Checklist.Insert(numbered.Keys.TakeWhile(n => n < number).Count(), row);
    }

    SetupStep? Current => Checklist.LastOrDefault(s => s.State is SetupStepState.Running or SetupStepState.Failed);

    public void Report(SetupProgress value)
    {
        activity?.Note(value.Line, value.Kind switch
        {
            SetupProgressKind.Error => ActivityKind.Error,
            SetupProgressKind.Command => ActivityKind.Command,
            SetupProgressKind.Warning => ActivityKind.Info,
            _ => ActivityKind.Detail,
        });
        if (value.Step is { } at)
        {
            Heading = value.Line;
            Step = at;
            Steps = value.Steps;
            Raise(nameof(StatusText), nameof(Percent), nameof(IsIndeterminate));
            if (value.Plan is { } plan && Checklist.Count == 0)
                for (var i = 0; i < plan.Count; i++) Add(i + 1, plan[i]);
            // Without a plan only the steps that were named are listed: a skipped number has no name to show.
            if (!numbered.ContainsKey(at)) Add(at, value.Line);
            foreach (var (number, row) in numbered) row.State = number < at ? SetupStepState.Done : number == at ? SetupStepState.Running : row.State;
        }
        else if (Current is { } current && value.Kind is SetupProgressKind.Info) current.Latest = value.Line;
        if (value.Kind == SetupProgressKind.Error) Stop(value.Line);
    }

    // A failure the run did not report itself, such as the exception it ended with, is the screen's to show.
    public void Finish(string? failure = null)
    {
        if (failure is not null && Error is null) Stop(failure);
        if (Error is null)
            foreach (var s in Checklist) s.State = SetupStepState.Done;
        IsRunning = false;
        Raise(nameof(StatusText));
    }

    void Stop(string error)
    {
        Error = error;
        if (Current is { } failed) failed.State = SetupStepState.Failed;
        Raise(nameof(StatusText));
    }

    public SetupStep? FailedStep => Checklist.FirstOrDefault(s => s.IsFailed);
}
