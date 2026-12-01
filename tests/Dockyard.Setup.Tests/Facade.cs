using Dockyard.Core;
using Dockyard.Hosts;

namespace Dockyard.Setup.Tests;

static class Facade
{
    // Over the test's own settings, and with the shell's profiles left alone.
    public static DockyardSetup For(IEngineHost host, TempSettings settings, IReadOnlyList<string>? kubeconfigs = null) =>
        new(host, settings.Settings, ShellProfilesFor.Nothing)
        {
            Kubeconfig = () => new Dockyard.Kind.HostKubeconfig(kubeconfigs ?? []),
            Errors = new ErrorLog(Path.Combine(Path.GetDirectoryName(settings.File)!, "setup-errors.log")),
        };
}
