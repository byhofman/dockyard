using Dockyard.Core;

namespace Dockyard.Tray;

// What the menu shows, all of it: Busy is what is running at the moment, Problem what failed last, CanRetry whether that
// can be run again, and UpdateVersion Dockyard's newest version when the last check said.
sealed record TrayState(IReadOnlyList<TrayEngine> Engines, bool HasDashboard, IReadOnlyList<TrayContainer> Containers, string? Busy, bool UpdateAvailable, string? Problem, IReadOnlyList<string>? KubeContexts = null, string? KubeContext = null, string? UpdateVersion = null, bool CanRetry = false);
