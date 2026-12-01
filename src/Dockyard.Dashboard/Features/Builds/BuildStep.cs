namespace Dockyard.Dashboard.Features.Builds;

sealed record BuildStep(int Number, string Name, StepState State, TimeSpan? Duration, IReadOnlyList<string> Lines)
{
    public bool IsInternal => Name.StartsWith("[internal]", StringComparison.Ordinal);
}
