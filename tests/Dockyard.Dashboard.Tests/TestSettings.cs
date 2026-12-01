using Dockyard.Dashboard.Common;

namespace Dockyard.Dashboard.Tests;

static class TestSettings
{
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void KeepInMemory() => DashboardSettings.KeepInMemory();
}
