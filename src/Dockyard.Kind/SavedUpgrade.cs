namespace Dockyard.Kind;

sealed record SavedUpgrade(string Cluster, string From, string To, string Folder);
