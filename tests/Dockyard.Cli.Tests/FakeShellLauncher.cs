namespace Dockyard.Cli.Tests;

sealed class FakeShellLauncher : IShellLauncher
{
    public Func<string, int> Behaviour { get; set; } = _ => 0;
    public string? Path { get; private set; }
    public string? Context { get; private set; }
    public string? Seen { get; set; }

    public int Run(string kubeconfig, string context)
    {
        Path = kubeconfig;
        Context = context;
        return Behaviour(kubeconfig);
    }
}
