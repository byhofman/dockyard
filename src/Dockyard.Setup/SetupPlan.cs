using Dockyard.Core;
using Dockyard.Hosts;

namespace Dockyard.Setup;

// What a setup run does, decided before anything changes from the request, what the host has and settings.json.
// Adds and Removes are what the request names; whether each still needs doing is NeedsAdding and NeedsRemoving, asked
// of the host as the run gets to it.
sealed record SetupPlan(IReadOnlyList<string> Problems, bool Dashboard, IReadOnlyList<Component> Removed, IReadOnlyList<ComponentInfo> Adds, IReadOnlyList<ComponentInfo> Removes)
{
    // with and without are flags, or the names of the components that have one.
    public static SetupPlan For(IReadOnlyList<ComponentInfo> catalog, IReadOnlyList<string> with, IReadOnlyList<string> without, bool headless,
        bool installed, bool hasDashboard, IReadOnlyCollection<Component> removedBefore)
    {
        with = [.. with.Select(name => FlagFor(catalog, name))];
        without = [.. without.Select(name => FlagFor(catalog, name))];
        var dashboard = DashboardChoice.Resolve(DashboardAsked(with, without, headless, installed), installed, hasDashboard,
            catalog.FirstOrDefault(c => c.Id == Component.Dashboard)?.Default ?? true);
        List<string> problems = [.. Conflicts(with, without), .. ComponentRules.Problems(catalog, with, without, [.. removedBefore, .. dashboard ? [] : new[] { Component.Dashboard }])];
        var removed = ComponentRules.Removed(catalog, removedBefore, with, without);
        if (!installed)
            foreach (var c in catalog.Where(c => LeftOutOfNewInstall(c, with, headless) && !removed.Contains(c.Id)))
                removed.Add(c.Id);
        // A new install leaves out what it is asked to by itself; an existing one adds and removes after bringing the rest up to date.
        return new(problems, dashboard, removed, installed ? Changed(catalog, with) : [], installed ? Changed(catalog, without) : []);
    }

    public static string FlagFor(IEnumerable<ComponentInfo> catalog, string name) =>
        catalog.FirstOrDefault(c => c.Flag is not null && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))?.Flag ?? name;

    public static IEnumerable<string> Conflicts(IReadOnlyList<string> with, IReadOnlyList<string> without) =>
        with.Intersect(without).Select(both => $"{both} is both wanted and not wanted");

    // Asked for or declined by flag; a headless request declines it for a new install. Null leaves it to DashboardChoice.
    public static bool? DashboardAsked(IReadOnlyList<string> with, IReadOnlyList<string> without, bool headless, bool installed) =>
        with.Contains(DockyardSetup.DashboardFlag) ? true
        : without.Contains(DockyardSetup.DashboardFlag) || headless && !installed ? false
        : null;

    // A new install has what is there by default, and a headless one no tray, unless the request names it. What is there
    // by its files is never recorded as left out.
    public static bool LeftOutOfNewInstall(ComponentInfo component, IReadOnlyCollection<string> with, bool headless) =>
        component.Flag is { } flag && !with.Contains(flag) && !ComponentRules.PresentByFiles(component.Id)
        && (!component.Default || headless && component.Id == Component.Tray);

    // The dashboard and the tray go with the install itself rather than as components of their own.
    public static IReadOnlyList<ComponentInfo> Changed(IReadOnlyList<ComponentInfo> catalog, IEnumerable<string> flags) =>
        [.. flags.Where(f => f is not (DockyardSetup.DashboardFlag or DockyardSetup.TrayFlag)).Select(f => ComponentRules.ByFlag(catalog, f)).OfType<ComponentInfo>()];

    // The setting keeps what this system's catalog does not know, such as another system's components.
    public static List<string> RemovedSetting(IReadOnlyList<ComponentInfo> catalog, IEnumerable<Component> removed, IEnumerable<string> before) =>
        [.. removed.Select(ComponentIds.Name).Concat(before.Where(n => ComponentIds.Find(catalog, n) is null)).Order(StringComparer.Ordinal)];

    // Removed earlier counts too: something else on the machine may answer for it meanwhile, such as a plugin of another package.
    public static async Task<bool> NeedsAdding(ComponentInfo component, IReadOnlyCollection<Component> removedBefore, Func<Component, Task<SemVer?>> installed) =>
        removedBefore.Contains(component.Id) || await installed(component.Id) is null;

    public static async Task<bool> NeedsRemoving(ComponentInfo component, Func<Component, Task<SemVer?>> installed) => await installed(component.Id) is not null;

    public static List<string> Steps(IReadOnlyList<string> phases, IEnumerable<ComponentInfo> adds, IEnumerable<ComponentInfo> removes, bool start) =>
    [
        .. phases,
        .. adds.Select(c => $"Adding {c.Title}"),
        .. removes.Select(c => $"Removing {c.Title}"),
        .. start ? [InstallPhases.StartingUp] : Array.Empty<string>(),
    ];

    // Installing never fails halfway unnoticed: a step that quietly did nothing would otherwise report success.
    public static string? Unfinished(bool reboot, bool installed, bool hasDashboard, bool dashboard) =>
        !reboot && !installed ? "Setup finished, but Dockyard is not installed"
        : hasDashboard != dashboard ? dashboard ? "The dashboard was not installed" : "The dashboard was not removed"
        : null;
}
