namespace Dockyard.Dashboard.Store;

// Type is the list's own order: kind clusters, then Compose projects, then containers of their own.
enum ContainerColumn { Type, Name, Image, State }
