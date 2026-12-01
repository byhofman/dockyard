namespace Dockyard.Cli;

sealed record CliBranch(string Name, string Description, IReadOnlyList<CliCommand> Commands) : CliNode(Name, Description);
