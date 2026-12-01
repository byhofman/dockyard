using Dockyard.Shared;

namespace Dockyard.Cli.Tests;

sealed class RecordingLauncher : IDashboardLauncher
{
    public List<string> Sections { get; } = [];
    public void Open(string? dashboardExe, SectionId section) => Sections.Add(DashboardPipe.Wire(section));
}
