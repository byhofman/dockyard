namespace Dockyard.Setup;

// Reports as it happens, on the caller's thread, which System.Progress does not.
internal sealed class ReportTo(Action<SetupProgress> report) : IProgress<SetupProgress>
{
    public void Report(SetupProgress value) => report(value);
}
