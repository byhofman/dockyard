using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Store;
using Dockyard.Engine;

namespace Dockyard.Dashboard.Features.Clusters;

// The engine's agent keeps the cloud provider, the forwarders and dockyard-nfs running; this is what it made of each
// cluster's ports, with what changed said once in the activity.
sealed class LoadBalancerStatus(ActivityLog activity)
{
    Dictionary<string, string> notes = [];
    readonly Dictionary<string, string> logged = [];

    // What failed for every cluster, such as kind's cloud provider: said once, above the containers, with or without clusters.
    public string ServicesError { get; private set; } = "";

    public string NotesFor(string cluster) => notes.GetValueOrDefault(cluster, "");

    // Said of an engine that is gone or not the one shown, it would stay up after the cause did.
    public void Forget() => ServicesError = "";

    public async Task Refresh(AgentClient agent)
    {
        ClusterServicesStatus report;
        try { report = await agent.ClusterStatusAsync(); }
        catch (Exception ex) when (ex is IOException or System.Net.Sockets.SocketException or InvalidOperationException or TimeoutException or System.Text.Json.JsonException)
        {
            // What the agent said last may no longer hold, and it is not there to say otherwise.
            ServicesError = "";
            notes = [];
            return;
        }
        var errors = LoadBalancers.ServiceErrors(report);
        if (errors != ServicesError && errors.Length > 0) activity.Note(errors, ActivityKind.Error);
        ServicesError = errors;
        foreach (var status in report.Clusters)
        {
            var note = LoadBalancers.Activity(status);
            if (note != logged.GetValueOrDefault(status.Cluster, "") && (note.Length > 0 || logged.ContainsKey(status.Cluster)))
                activity.Note($"{status.Cluster} load balancer: {(note.Length > 0 ? note : "no ports")}", ActivityKind.Info);
            logged[status.Cluster] = note;
        }
        notes = report.Clusters.ToDictionary(st => st.Cluster, st => LoadBalancers.Notes(st));
    }
}
