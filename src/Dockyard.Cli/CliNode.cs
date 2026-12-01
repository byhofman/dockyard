namespace Dockyard.Cli;

// A command or a group of them in the dockyard command tree.
abstract record CliNode(string Name, string Description);
