using System.ComponentModel;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class EditSettings : CommandSettings
{
    [CommandArgument(0, "<name>")]
    [Description(ClusterNameAttribute.Description)]
    [ClusterName]
    public string Name { get; init; } = "";

    [CommandOption("--addons <names>")]
    [Description("All the add-ons it should have, comma separated: metrics-server, traefik, cert-manager, victoria-metrics, headlamp (with traefik); none for none")]
    public string? Addons { get; init; }

    [CommandOption("--storage <kind>")]
    [Description("none or nfs; the host folder needs recreate")]
    public string? Storage { get; init; }
}
