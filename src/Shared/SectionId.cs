namespace Dockyard.Shared;

// Where the dashboard opens. The tray, the command line and --section name them by their lower-case id, never by the
// title a section shows.
enum SectionId
{
    Containers,
    Images,
    Volumes,
    Networks,
    Builds,
    Disk,
    Settings,
    Tools,
    Registries,
    Setup,
}
