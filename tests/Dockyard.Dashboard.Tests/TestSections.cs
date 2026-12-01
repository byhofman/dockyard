using Dockyard.Dashboard.Features.Containers;
using Dockyard.Dashboard.Features.Resources;
using Dockyard.Dashboard.Shell;
using Dockyard.Dashboard.Store;

namespace Dockyard.Dashboard.Tests;

// A section built with what a shell gives it, over a session of the test's own.
static class TestSections
{
    public static ImagesViewModel Images(ShellViewModel shell, EngineSession session) => new(shell.Notices, shell, session, shell.Clusters);

    public static ContainersViewModel Containers(ShellViewModel shell, EngineSession session, ComposeProjects.Runner? compose = null) =>
        new(shell.Notices, shell, session, shell.Tools, shell.Logs, shell.Clusters, compose);
}
