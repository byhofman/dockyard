using System.Diagnostics;

namespace Dockyard.Cli;

sealed class SystemShellLauncher : IShellLauncher
{
    public int Run(string kubeconfig, string context)
    {
        var start = new ProcessStartInfo(ShellFile()) { UseShellExecute = false };
        start.Environment["KUBECONFIG"] = kubeconfig;
        start.Environment["DOCKYARD_CONTEXT"] = context;
        // Ctrl+C goes to the whole foreground group: the shell takes it, and this command stays to delete the file.
        ConsoleCancelEventHandler ignore = (_, e) => e.Cancel = true;
        System.Console.CancelKeyPress += ignore;
        try
        {
            using var shell = Process.Start(start) ?? throw new InvalidOperationException("The shell did not start");
            shell.WaitForExit();
            return shell.ExitCode;
        }
        finally { System.Console.CancelKeyPress -= ignore; }
    }

    // The parent shell would be the better choice on Windows, but finding it takes native calls; pwsh and powershell are always there to fall back on.
    static string ShellFile() =>
        OperatingSystem.IsWindows()
            ? Dockyard.Core.ShellTerminal.OnPath("pwsh") ? "pwsh" : "powershell"
            : Environment.GetEnvironmentVariable("SHELL") is { Length: > 0 } shell ? shell : "/bin/sh";
}
