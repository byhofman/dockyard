using System.Diagnostics;
using Dockyard.Shared;

namespace Dockyard.Cli;

sealed class SystemDashboardLauncher : IDashboardLauncher
{
    public void Open(string? dashboardExe, SectionId section)
    {
        if (DashboardPipe.TrySend(new DashboardCommand.Show(section))) return;
        if (dashboardExe is null || !File.Exists(dashboardExe)) return;
        try
        {
            Process.Start(new ProcessStartInfo(dashboardExe, DashboardPipe.Arguments(section)) { UseShellExecute = false })?.Dispose();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            System.Console.Error.WriteLine($"The dashboard could not be opened: {Dockyard.Core.ErrorLog.For("cli").Explain(e, "opening the dashboard")}");
        }
    }
}
