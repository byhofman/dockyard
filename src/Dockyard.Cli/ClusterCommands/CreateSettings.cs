using System.ComponentModel;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class CreateSettings : CommandSettings
{
    [CommandArgument(0, "<name>")]
    [Description(ClusterNameAttribute.Description)]
    [ClusterName]
    public string Name { get; init; } = "";

    [CommandOption("--workers <n>")]
    [Description("Worker nodes besides the control plane, 0 to 10")]
    public int Workers { get; init; }

    [CommandOption("--addons <names>")]
    [Description("metrics-server, traefik, cert-manager, victoria-metrics, headlamp (with traefik), comma separated; they need Helm")]
    public string? Addons { get; init; }

    [CommandOption("--storage <kind>")]
    [Description("Storage every node uses at once: none, host-folder or nfs (with Helm)")]
    public string? Storage { get; init; }

    [CommandOption("--no-load-balancer")]
    [Description("No load balancer for its LoadBalancer services")]
    public bool NoLoadBalancer { get; init; }

    [CommandOption("--ports <ports>")]
    [Description("Fixed ports on 127.0.0.1 for its load balancer; none when not given")]
    public string? Ports { get; init; }

    [CommandOption("-f|--file <definition>")]
    [Description("kind's cluster config to make it from, or - for standard input")]
    public string? File { get; init; }

    [CommandOption("--kubernetes <version>")]
    [Description("The Kubernetes version, one this kind brings; its default when not given")]
    public string? Kubernetes { get; init; }
}
