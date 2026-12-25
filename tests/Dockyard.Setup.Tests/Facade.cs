using Dockyard.Core;
using Dockyard.Hosts;

namespace Dockyard.Setup.Tests;

static class Facade
{
    // Over the test's own settings and cluster folder, with the shell's profiles left alone, and blind to a dashboard
    // this machine has open.
    public static DockyardSetup For(IEngineHost host, TempSettings settings, IReadOnlyList<string>? kubeconfigs = null) =>
        new(host, settings.Settings, ShellProfilesFor.Nothing)
        {
            Kubeconfig = () => new Dockyard.Kind.HostKubeconfig(kubeconfigs ?? []),
            Errors = settings.Errors,
            ClusterFolder = settings.ClusterFolder,
            DashboardOpen = () => false,
        };
}
