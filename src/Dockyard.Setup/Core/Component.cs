namespace Dockyard.Core;

// Engine is Dockyard's Windows engine; SystemDocker is a Linux host's own Docker packages, which Dockyard only keeps up to date.
// DockyardEngine is the engine release (engine/v…): the Mac's VM image, the WSL distro's and the Linux host's Dockyard part.
public enum Component { DockyardCli, DockerCli, Engine, Compose, Buildx, LinuxEngine, Tray, Dashboard, Kind, Kubectl, Helm, SystemDocker, DockyardEngine }
