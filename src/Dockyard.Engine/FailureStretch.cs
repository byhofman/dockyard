namespace Dockyard.Engine;

// For a loop that retries: the first failure of a stretch and the recovery after it go to the log, so an outage leaves one
// line rather than none or one per try. A different failure within the stretch is written too. A failure none of
// Dockyard's own code expects is written with its trace.
public sealed class FailureStretch(Action<string> log, string what)
{
    readonly object gate = new();
    string? last;

    public bool Failing
    {
        get { lock (gate) return last is not null; }
    }

    public void Failed(Exception e)
    {
        var line = KnownFailures.IsKnown(e) ? e.Message : e.ToString();
        lock (gate)
        {
            if (line == last) return;
            last = line;
        }
        log($"{what}: {line}");
    }

    public void Recovered()
    {
        lock (gate)
        {
            if (last is null) return;
            last = null;
        }
        log($"{what}: works again");
    }
}
