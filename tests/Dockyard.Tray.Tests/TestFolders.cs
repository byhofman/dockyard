using System.Runtime.CompilerServices;

namespace Dockyard.Tray.Tests;

// The cluster definitions and kubeconfig that code under test falls back to are folders of the tests' own, never those of
// whoever runs them, whose Dockyard may be installed on this machine.
static class TestFolders
{
    static readonly string Folder = Directory.CreateTempSubdirectory("dockyard-tray-tests-").FullName;

    [ModuleInitializer]
    internal static void Redirect()
    {
        if (Environment.GetEnvironmentVariable("DOCKYARD_ENGINE_TESTS") == "1") return;
        Dockyard.Kind.ClusterDefinitions.Folder = Path.Combine(Folder, "clusters");
        Environment.SetEnvironmentVariable("KUBECONFIG", Path.Combine(Folder, "kubeconfig"));
    }
}
