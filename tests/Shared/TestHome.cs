using System.Runtime.CompilerServices;

namespace Dockyard.Tests.Shared;

// Every default path of the apps (settings, logs, cluster definitions, ~/.dockyard, ~/.docker, ~/.kube, LaunchAgents) is
// under the home folder, read when first used. Pointing HOME at a folder of the tests' own before any of them is read keeps
// a plain dotnet test off the files of whoever runs it, whose Dockyard may be installed on this machine. Windows takes its
// folders from the shell, not from HOME; its runs are on throwaway runners. The engine tests opt in to the real machine.
static class TestHome
{
    [ModuleInitializer]
    internal static void Redirect()
    {
        if (Environment.GetEnvironmentVariable(OptInGate.Variable(OptIn.Engine)) == "1") return;
        var home = Directory.CreateTempSubdirectory("dockyard-test-home-").FullName;
        Environment.SetEnvironmentVariable("HOME", home);
        foreach (var name in new[] { "XDG_CONFIG_HOME", "XDG_DATA_HOME", "DOCKER_CONFIG", "DOCKER_HOST", "DOCKER_CONTEXT" })
            Environment.SetEnvironmentVariable(name, null);
    }
}
