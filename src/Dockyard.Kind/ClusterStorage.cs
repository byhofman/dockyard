namespace Dockyard.Kind;

// How a cluster was made, so it can be made again: kind keeps no copy of the config it was given.
enum ClusterStorage { None, HostFolder, Nfs }
