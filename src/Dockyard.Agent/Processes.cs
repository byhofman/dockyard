using System.Diagnostics;

namespace Dockyard.Agent;

static class Processes
{
    public static async Task<int> Exit(string file, string[] args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = false, RedirectStandardError = true })!;
            // A rule that is already there or a command that fails is reported by the exit code, not on the console.
            await p.StandardError.ReadToEndAsync();
            await p.WaitForExitAsync();
            return p.ExitCode;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return 127;
        }
    }
}
