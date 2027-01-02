using Dockyard.Kind;

namespace Dockyard.Core;

// What each component needs to do its work, and so what stops working when one goes. A component that is not in a host's
// catalog is left out: the docker command of a Linux host is the system's Docker.
static class ComponentRelations
{
    static readonly (Component Component, Component Needs)[] Table =
    [
        (Component.Engine, Component.DockerCli),
        (Component.LinuxEngine, Component.DockerCli),
        (Component.DockyardEngine, Component.LinuxEngine),
        (Component.DockyardEngine, Component.SystemDocker),
        (Component.Compose, Component.DockerCli),
        (Component.Compose, Component.SystemDocker),
        (Component.Buildx, Component.DockerCli),
        (Component.Buildx, Component.SystemDocker),
        (Component.Kind, Component.LinuxEngine),
        (Component.Kind, Component.SystemDocker),
    ];

    // Parts of the dashboard and the dockyard command that are no component themselves.
    static readonly (string Feature, Component Needs)[] Features =
    [
        ("clusters", Component.Kind),
        ($"cluster add-ons ({string.Join(", ", ClusterAddons.All.Select(a => a.Title))})", Component.Helm),
        ("NFS storage for clusters", Component.Helm),
    ];

    public static IReadOnlyList<ComponentInfo> NeedsOf(IReadOnlyList<ComponentInfo> catalog, Component id) =>
        [.. Table.Where(r => r.Component == id).SelectMany(r => catalog.Where(c => c.Id == r.Needs))];

    public static IReadOnlyList<ComponentInfo> UsersOf(IReadOnlyList<ComponentInfo> catalog, Component id) =>
        [.. Table.Where(r => r.Needs == id).SelectMany(r => catalog.Where(c => c.Id == r.Component))];

    public static IReadOnlyList<string> FeaturesOn(Component id) => [.. Features.Where(f => f.Needs == id).Select(f => f.Feature)];
}
