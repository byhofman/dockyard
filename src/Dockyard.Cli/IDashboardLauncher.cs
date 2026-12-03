using Dockyard.Shared;

namespace Dockyard.Cli;

interface IDashboardLauncher
{
    void Open(string? dashboardExe, SectionId section);
}
