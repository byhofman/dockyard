namespace Dockyard.Dashboard.Features.Builds;

sealed record StepRow(BuildStep Step, double Share)
{
    public string Name => Step.Name;
    public bool IsDone => Step.State == StepState.Done;
    public bool IsCached => Step.State == StepState.Cached;
    public bool IsFailed => Step.State is StepState.Failed or StepState.Canceled;
    public bool IsRunning => Step.State == StepState.Running;
    public bool IsInternal => Step.IsInternal;
    public string DurationText => IsCached ? "cached" : Step.Duration is { } d ? BuildHistory.Format(d) : IsFailed ? "failed" : "";
    public bool HasLines => Step.Lines.Count > 0;
    public string Lines => string.Join('\n', Step.Lines);
    public override string ToString() => Name;
}
