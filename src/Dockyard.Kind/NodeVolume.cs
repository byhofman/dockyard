namespace Dockyard.Kind;

// Files of a node-local volume, a folder in a node container that goes when the node does.
sealed record NodeVolume(string Volume, string Node, string Path);
