using System.ComponentModel;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class ComponentTargetSettings : ComponentNameSettings
{
    [CommandArgument(1, "[version]")]
    [Description("The version to hold it at, such as 1.2.3, or latest to follow the newest; without it, the version it is held at")]
    public string? Version { get; init; }
}
