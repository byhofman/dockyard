using System.Text.Json.Nodes;
using Dockyard.Kind;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class ClusterStorageCommand : AsyncCommand<ClusterStorageSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, ClusterStorageSettings s, CancellationToken cancellation)
    {
        var volumes = await new Clusters(Console.WriteLine).Volumes(s.Name);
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
