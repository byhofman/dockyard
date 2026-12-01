using System.ComponentModel;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class UpgradeSettings : CommandSettings
{
    [CommandArgument(0, "<name>")]
    [Description(ClusterNameAttribute.Description)]
    [ClusterName]
    public string Name { get; init; } = "";

    [CommandOption("--kubernetes <version>")]
    [Description("The version to go to: a newer patch or the next minor version, which is taken when not given")]
    public string? Kubernetes { get; init; }
}
