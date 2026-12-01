using System.Globalization;

namespace Dockyard.Dashboard.Features.Builds;

sealed record BuildRecord(string Ref, string Name, DateTimeOffset Started, DateTimeOffset? Completed, string Status, int TotalSteps, int CompletedSteps, int CachedSteps)
{
    public bool IsRunning => Status.Equals("Running", StringComparison.OrdinalIgnoreCase);
    public bool IsOk => Status.Equals("Completed", StringComparison.OrdinalIgnoreCase);
    public bool IsFailed => !IsOk && !IsRunning;
    public TimeSpan? Duration => Completed - Started;
    public string StartedText => Started.ToLocalTime().ToString("d MMM yyyy HH:mm:ss", CultureInfo.CurrentCulture);
    public string DurationText => IsRunning ? "running" : Duration is { } d ? BuildHistory.Format(d) : "";
    public string StepsText => $"{CompletedSteps}/{TotalSteps} ({CachedSteps} cached)";
    public string StepsLine => $"Steps {StepsText}";
    public override string ToString() => Name;
    public string StatusText => IsOk ? "Succeeded" : IsRunning ? "Running" : Status.Equals("Canceled", StringComparison.OrdinalIgnoreCase) ? "Canceled" : "Failed";
}
