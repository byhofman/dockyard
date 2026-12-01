using System.ComponentModel;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class RecreateSettings : CommandSettings
{
    [CommandArgument(0, "<name>")]
    [Description(ClusterNameAttribute.Description)]
    [ClusterName]
    public string Name { get; init; } = "";

    [CommandOption("-f|--file <definition>")]
    [Description("kind's cluster config to make it from instead of its own, or - for standard input")]
    public string? File { get; init; }
}
