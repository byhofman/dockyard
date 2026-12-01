using System.ComponentModel;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class ClusterStorageSettings : ListSettings
{
    [CommandArgument(0, "<name>")]
    [Description(ClusterNameAttribute.Description)]
    [ClusterName]
    public string Name { get; init; } = "";
}
