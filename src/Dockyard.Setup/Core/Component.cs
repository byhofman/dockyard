using Dockyard.Hosts;

namespace Dockyard.Core;

// Engine is Dockyard's Windows engine; SystemDocker is a Linux host's own Docker packages, which Dockyard only keeps up to date.
public enum Component { DockyardCli, DockerCli, Engine, Compose, Buildx, LinuxEngine, Tray, Dashboard, Kind, Kubectl, Helm, SystemDocker }

// The names components go by in settings.json, updates.json, the rows the apps show and the steps handed to another
// process. SystemDocker's is "Engine", as earlier installs stored it, so a name means a component only within one host's catalog.
public static class ComponentIds
{
    public static string Name(Component component) => component == Component.SystemDocker ? "Engine" : component.ToString();

    internal static Component? Find(IEnumerable<ComponentInfo> catalog, string name) =>
        catalog.FirstOrDefault(c => c.Name == name)?.Id;

    internal static Component Parse(IEnumerable<ComponentInfo> catalog, string name) =>
        Find(catalog, name) ?? throw new ArgumentException($"There is no component {name} here");

    internal static IReadOnlySet<Component> FindAll(IEnumerable<ComponentInfo> catalog, IEnumerable<string> names)
    {
        var list = catalog as IReadOnlyCollection<ComponentInfo> ?? catalog.ToList();
        return names.Select(n => Find(list, n)).OfType<Component>().ToHashSet();
    }
}
