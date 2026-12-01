using Dockyard.Kind;

namespace Dockyard.Cli;

sealed record ClusterInfo(ClusterLine Line, ClusterDefinition? Definition, IReadOnlyList<ClusterNode> Nodes, string Context);
