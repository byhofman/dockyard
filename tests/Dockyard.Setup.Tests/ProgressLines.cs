namespace Dockyard.Setup.Tests;

sealed class ProgressLines : IProgress<SetupProgress>
{
    public List<SetupProgress> All { get; } = [];
    public void Report(SetupProgress value) => All.Add(value);
}
