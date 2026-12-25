using System.Runtime.CompilerServices;
using Dockyard.Dashboard.Features.Resources;

namespace Dockyard.Dashboard.Tests;

// The cluster definitions, saved scans and kubeconfig the tests make or read are folders of their own, never those of
// whoever runs them, whose Dockyard may be installed on this machine.
static class TestFolders
{
    [ModuleInitializer]
    internal static void Redirect()
    {
        if (Environment.GetEnvironmentVariable("DOCKYARD_ENGINE_TESTS") == "1") return;
        ClusterDefinitions.Folder = Path.Combine(TestLogs.Folder, "clusters");
        ImageScans.DefaultFolder = Path.Combine(TestLogs.Folder, "scans");
        Environment.SetEnvironmentVariable("KUBECONFIG", Path.Combine(TestLogs.Folder, "kubeconfig"));
    }
}
