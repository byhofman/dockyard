using System.Text.Json.Nodes;
using Dockyard.Kind;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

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
