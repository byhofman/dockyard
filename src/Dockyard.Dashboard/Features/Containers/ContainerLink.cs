namespace Dockyard.Dashboard.Features.Containers;

// Where a link in a container's details goes: a volume by name, a folder on this computer, or a file or folder in the
// container.
sealed record ContainerLink(ContainerLinkKind Kind, string Target);
