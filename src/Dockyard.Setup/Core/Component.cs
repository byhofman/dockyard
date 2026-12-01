namespace Dockyard.Core;

// Engine is Dockyard's Windows engine; SystemDocker is a Linux host's own Docker packages, which Dockyard only keeps up to date.
public enum Component { DockyardCli, DockerCli, Engine, Compose, Buildx, LinuxEngine, Tray, Dashboard, Kind, Kubectl, Helm, SystemDocker }
