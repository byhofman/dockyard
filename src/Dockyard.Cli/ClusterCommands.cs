using System.ComponentModel;
using System.Text.Json.Nodes;
using Dockyard.Kind;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class NameSettings : CommandSettings
{
    [CommandArgument(0, "<name>")]
    [Description("The cluster: lower case letters, digits, . and -")]
    public string Name { get; init; } = "";

    public override ValidationResult Validate() =>
        Kind.KindNames.IsValid(Name) ? ValidationResult.Success() : ValidationResult.Error("A cluster name is lower case letters, digits, . and -");
}

sealed class CreateSettings : CommandSettings
{
    [CommandArgument(0, "<name>")]
    [Description("The cluster: lower case letters, digits, . and -")]
    public string Name { get; init; } = "";

    [CommandOption("--workers <n>")]
    [Description("Worker nodes besides the control plane, 0 to 10")]
    public int Workers { get; init; }

    [CommandOption("--addons <names>")]
    [Description("metrics-server, traefik, cert-manager, victoria-metrics, headlamp (with Helm), comma separated")]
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

    public override ValidationResult Validate() =>
        Kind.KindNames.IsValid(Name) ? ValidationResult.Success() : ValidationResult.Error("A cluster name is lower case letters, digits, . and -");
}

sealed class RecreateSettings : CommandSettings
{
    [CommandArgument(0, "<name>")]
    public string Name { get; init; } = "";

    [CommandOption("-f|--file <definition>")]
    [Description("kind's cluster config to make it from instead of its own, or - for standard input")]
    public string? File { get; init; }
}

sealed class UpgradeSettings : CommandSettings
{
    [CommandArgument(0, "<name>")]
    public string Name { get; init; } = "";

    [CommandOption("--kubernetes <version>")]
    [Description("The version to go to: a newer patch or the next minor version, which is taken when not given")]
    public string? Kubernetes { get; init; }
}

sealed class ClusterUpgradeCommand : AsyncCommand<UpgradeSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, UpgradeSettings s, CancellationToken cancellation)
    {
        return await new Clusters(Console.WriteLine).Upgrade(Clusters.ValidName(s.Name), s.Kubernetes) ? 0 : 1;
    }
}

sealed class ClusterListCommand : AsyncCommand<ListSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, ListSettings s, CancellationToken cancellation)
    {
        var clusters = await new Clusters(Console.WriteLine).List();
        if (clusters.Count == 0 && !s.Json && !s.Quiet)
        {
            Console.WriteLine("No clusters");
            return 0;
        }
        var list = new CliList("NAME", "KUBERNETES", "NODES", "DETAILS");
        foreach (var c in clusters) list.Add(c.Line.Name, [c.Line.Name, c.Line.Kubernetes, c.Line.Nodes, c.Line.Details], Json(c));
        list.Write(AnsiConsole.Console, s);
        return 0;
    }

    static JsonArray Nodes(ClusterInfo c) =>
        [.. c.Nodes.Select(n => (JsonNode?)new JsonObject { ["name"] = n.Name, ["role"] = n.Role, ["state"] = n.State, ["image"] = n.Image })];

    internal static JsonObject Json(ClusterInfo c) => new()
    {
        ["name"] = c.Line.Name,
        ["kubernetes"] = c.Line.Kubernetes == "-" ? null : c.Line.Kubernetes,
        ["context"] = c.Context,
        ["nodes"] = Nodes(c),
        ["madeByDockyard"] = c.Definition is not null,
        ["storage"] = c.Definition is { } d ? ClusterDefinitions.StorageKey(d.Storage) : null,
        ["loadBalancer"] = c.Definition?.LoadBalancer,
        ["ports"] = c.Definition is { } p ? new JsonArray([.. p.LoadBalancerPorts.Select(port => (JsonNode?)port)]) : null,
        ["addons"] = c.Definition is { } a ? CliList.Strings(a.AddonList.Select(x => x.Release)) : null,
    };

    internal static CliDetails Details(ClusterInfo c)
    {
        var details = new CliDetails()
            .Add("Name", "name", c.Line.Name)
            .Add("Kubernetes", "kubernetes", c.Line.Kubernetes == "-" ? null : c.Line.Kubernetes)
            .Add("Context", "context", c.Context)
            .Add("Nodes", "nodes", Nodes(c), c.Line.Nodes);
        foreach (var node in c.Nodes)
            details.AddText($"  {node.Name}", $"{node.Role}, {node.State}, {node.Image}");
        if (c.Definition is not { } d)
            return details
                .Add("Made by Dockyard", "madeByDockyard", false, "no: made elsewhere, so Dockyard has no definition of it")
                .AddJson("storage", null).AddJson("loadBalancer", null).AddJson("ports", null).AddJson("addons", null);
        return details
            .Add("Made by Dockyard", "madeByDockyard", true)
            .Add("Storage", "storage", ClusterDefinitions.StorageKey(d.Storage))
            .Add("Load balancer", "loadBalancer", d.LoadBalancer)
            .Add("Ports", "ports", new JsonArray([.. d.LoadBalancerPorts.Select(port => (JsonNode?)port)]),
                d.LoadBalancerPorts.Count == 0 ? "none fixed" : string.Join(", ", d.LoadBalancerPorts))
            .Add("Add-ons", "addons", CliList.Strings(d.AddonList.Select(x => x.Release)),
                d.AddonList.Count == 0 ? "none" : string.Join(", ", d.AddonList.Select(x => x.Title)));
    }
}

sealed class ClusterDescribeSettings : DescribeSettings
{
    [CommandArgument(0, "<name>")]
    [Description("The cluster: lower case letters, digits, . and -")]
    public string Name { get; init; } = "";
}

sealed class ClusterDescribeCommand : AsyncCommand<ClusterDescribeSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, ClusterDescribeSettings s, CancellationToken cancellation)
    {
        ClusterListCommand.Details(await new Clusters(Console.WriteLine).Describe(Clusters.ValidName(s.Name))).Write(AnsiConsole.Console, s);
        return 0;
    }
}


sealed class ClusterCreateCommand : AsyncCommand<CreateSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, CreateSettings s, CancellationToken cancellation)
    {
        await new Clusters(Console.WriteLine).Create(s.Name, s.Workers, Clusters.Addons(s.Addons), Clusters.Storage(s.Storage), !s.NoLoadBalancer, Clusters.Ports(s.Ports), Files.Read(s.File), s.Kubernetes);
        return 0;
    }
}

sealed class ClusterRecreateCommand : AsyncCommand<RecreateSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, RecreateSettings s, CancellationToken cancellation)
    {
        await new Clusters(Console.WriteLine).Recreate(Clusters.ValidName(s.Name), Files.Read(s.File));
        return 0;
    }
}

sealed class ClusterDeleteCommand : AsyncCommand<NameSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, NameSettings s, CancellationToken cancellation)
    {
        await new Clusters(Console.WriteLine).Delete(s.Name);
        return 0;
    }
}

sealed class EditSettings : CommandSettings
{
    [CommandArgument(0, "<name>")]
    [Description("The cluster: lower case letters, digits, . and -")]
    public string Name { get; init; } = "";

    [CommandOption("--addons <names>")]
    [Description("All the add-ons it should have, comma separated: metrics-server, traefik, cert-manager, victoria-metrics, headlamp; none for none")]
    public string? Addons { get; init; }

    [CommandOption("--storage <kind>")]
    [Description("none or nfs; the host folder needs recreate")]
    public string? Storage { get; init; }
}

sealed class ClusterEditCommand : AsyncCommand<EditSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, EditSettings s, CancellationToken cancellation)
    {
        await new Clusters(Console.WriteLine).Edit(s.Name, s.Addons == "none" ? "" : s.Addons, s.Storage);
        return 0;
    }
}

sealed class ClusterDashboardTokenCommand : AsyncCommand<NameSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, NameSettings s, CancellationToken cancellation)
    {
        await new Clusters(Console.WriteLine).DashboardToken(s.Name);
        return 0;
    }
}

sealed class LoadSettings : CommandSettings
{
    [CommandArgument(0, "<name>")]
    [Description("The cluster: lower case letters, digits, . and -")]
    public string Name { get; init; } = "";

    [CommandArgument(1, "<image>")]
    [Description("Images on the Linux engine, such as myapp:1.0")]
    public string[] Images { get; init; } = [];

    public override ValidationResult Validate() =>
        !Kind.KindNames.IsValid(Name) ? ValidationResult.Error("A cluster name is lower case letters, digits, . and -")
        : Images.Length == 0 ? ValidationResult.Error("Name at least one image")
        : ValidationResult.Success();
}

sealed class ClusterLoadCommand : AsyncCommand<LoadSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, LoadSettings s, CancellationToken cancellation)
    {
        await new Clusters(Console.WriteLine).Load(s.Name, s.Images);
        return 0;
    }
}

sealed class ClusterStorageSettings : ListSettings
{
    [CommandArgument(0, "<name>")]
    [Description("The cluster: lower case letters, digits, . and -")]
    public string Name { get; init; } = "";
}

sealed class ClusterStorageCommand : AsyncCommand<ClusterStorageSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, ClusterStorageSettings s, CancellationToken cancellation)
    {
        var volumes = await new Clusters(Console.WriteLine).Volumes(Clusters.ValidName(s.Name));
        if (volumes.Count == 0 && !s.Json && !s.Quiet)
        {
            Console.WriteLine("No volumes and no claims");
            return 0;
        }
        var list = new CliList("CLAIM", "CLASS", "SIZE", "ACCESS", "STATUS", "FILES");
        foreach (var v in volumes)
            list.Add(v.Name ?? v.ClaimText, [v.ClaimText, v.StorageClass ?? "-", v.Size ?? "-", v.AccessText, v.Status, Clusters.HostFolder(v) ?? v.Where], Json(v));
        list.Write(AnsiConsole.Console, s);
        return 0;
    }

    internal static JsonObject Json(ClusterVolume v) => new()
    {
        ["volume"] = v.Name,
        ["namespace"] = v.Namespace,
        ["claim"] = v.Claim,
        ["storageClass"] = v.StorageClass,
        ["size"] = v.Size,
        ["accessModes"] = CliList.Strings(v.AccessModes),
        ["status"] = v.Status,
        ["provider"] = v.Name is null ? null : v.Provider switch { VolumeProvider.Nfs => "nfs", VolumeProvider.SharedFolder => "host-folder", VolumeProvider.NodeLocal => "node", _ => "other" },
        ["location"] = v.Name is null ? null : v.Where,
        ["engineFolder"] = v.EnginePath,
        ["hostFolder"] = Clusters.HostFolder(v),
    };
}

sealed class ClusterUseCommand : AsyncCommand<NameSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, NameSettings s, CancellationToken cancellation)
    {
        await new Clusters(Console.WriteLine).Use(s.Name);
        return 0;
    }
}

sealed class ClusterKubeconfigCommand : AsyncCommand<NameSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, NameSettings s, CancellationToken cancellation)
    {
        await new Clusters(Console.WriteLine).Kubeconfig(s.Name);
        return 0;
    }
}

sealed class ClusterDefinitionCommand : Command<NameSettings>
{
    public override int Execute(CommandContext context, NameSettings s, CancellationToken cancellation)
    {
        new Clusters(Console.WriteLine).Definition(s.Name);
        return 0;
    }
}
