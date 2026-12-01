using System.Runtime.CompilerServices;
using Dockyard.Dashboard.Common;

namespace Dockyard.Dashboard.Tests;

// Failures the tests provoke are written to a log of their own, never to the dashboard's log of whoever runs them.
static class TestLogs
{
    public static readonly string Folder = Directory.CreateTempSubdirectory("dockyard-dashboard-tests-").FullName;

    [ModuleInitializer]
    internal static void Redirect() => Failures.LogFile = Path.Combine(Folder, "dashboard-errors.log");
}
