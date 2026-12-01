namespace Dockyard.Cli;

interface IShellLauncher
{
    // Starts the person's shell on the kubeconfig, waits for it and gives its exit code.
    int Run(string kubeconfig, string context);
}
