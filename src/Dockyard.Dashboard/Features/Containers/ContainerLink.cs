namespace Dockyard.Dashboard.Features.Containers;

// Where a link in a container's details goes: a volume by name, or a folder on this computer.
sealed record ContainerLink(ContainerLinkKind Kind, string Target);
