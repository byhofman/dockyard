using Dockyard.Hosts;

namespace Dockyard.Core;

// What can be added and removed, on what grounds, and what stays removed across a rerun of setup.
static class ComponentRules
{
    public const string LastAppReason = "Dockyard needs an app to update and uninstall it: keep the CLI or the dashboard";
    static Component[] Apps => ThisApp.Components;

    // Every name --with and --without accept on any system. Whether it exists on this one is a host's catalog's business.
    public static readonly string[] KnownFlags = ["cli", "dashboard", "tray", "compose", "buildx", "kind", "kubectl", "helm", "linux-engine", "windows-engine"];

    public static ComponentInfo? ByFlag(IEnumerable<ComponentInfo> catalog, string flag) => catalog.FirstOrDefault(c => c.Flag == flag);

    // Why this cannot be removed right now, or null when it can. present: the components installed at the moment.
    public static string? WhyNotRemovable(IReadOnlyList<ComponentInfo> catalog, Component id, IReadOnlySet<Component> present)
    {
        var component = catalog.FirstOrDefault(c => c.Id == id);
        if (component is null) return $"There is no {ComponentIds.Name(id)} here";
        if (component.RequiredBecause is { } reason) return $"{component.Title} is required: {reason}";
        if (component.IsEngine && !catalog.Any(c => c.IsEngine && c.Id != id && present.Contains(c.Id)))
            return $"{component.Title} is the last engine left, and Dockyard does nothing without one. Uninstall removes Dockyard altogether.";
        if (Apps.Contains(id) && !catalog.Any(c => Apps.Contains(c.Id) && c.Id != id && present.Contains(c.Id)))
            return LastAppReason;
        return null;
    }

    // Problems with a silent request, before anything changes. removedBefore holds the dashboard when it is not there.
    public static IReadOnlyList<string> Problems(IReadOnlyList<ComponentInfo> catalog, IReadOnlyList<string> with, IReadOnlyList<string> without, IReadOnlyCollection<Component> removedBefore)
    {
        List<string> problems = [];
        foreach (var flag in with.Concat(without))
            if (ByFlag(catalog, flag) is null && catalog.All(c => c.RequiredFlag != flag)) problems.Add($"{flag} does not exist on this system");
        foreach (var flag in without)
            if (catalog.FirstOrDefault(c => c.RequiredFlag == flag) is { RequiredBecause: { } reason } required) problems.Add($"{required.Title} is required: {reason}");

        var gone = new HashSet<Component>(removedBefore);
        foreach (var flag in without) if (ByFlag(catalog, flag) is { } c) gone.Add(c.Id);
        foreach (var flag in with) if (ByFlag(catalog, flag) is { } c) gone.Remove(c.Id);
        var engines = catalog.Where(c => c.IsEngine).ToList();
        if (engines.Count > 0 && engines.All(e => gone.Contains(e.Id)))
            problems.Add("At least one engine has to stay. Uninstall removes Dockyard altogether.");
        var apps = catalog.Where(c => Apps.Contains(c.Id)).ToList();
        if (apps.Count > 0 && apps.All(a => gone.Contains(a.Id))) problems.Add(LastAppReason);
        return problems;
    }

    // The dashboard is there when its files are, never by RemovedComponents, so it is never recorded there; every other
    // component is there unless RemovedComponents names it.
    public static bool PresentByFiles(Component id) => id == Component.Dashboard;

    public static List<Component> Removed(IEnumerable<ComponentInfo> catalog, IEnumerable<Component> before, IEnumerable<string> with, IEnumerable<string> without)
    {
        var list = catalog.ToList();
        var removed = new HashSet<Component>(before);
        foreach (var flag in without) if (ByFlag(list, flag) is { } c) removed.Add(c.Id);
        foreach (var flag in with) if (ByFlag(list, flag) is { } c) removed.Remove(c.Id);
        removed.RemoveWhere(PresentByFiles);
        return removed.OrderBy(ComponentIds.Name, StringComparer.Ordinal).ToList();
    }
}
