using System.Text.Json;

namespace Dockyard.Kind;

// Reads a cluster with the kubectl in its control plane, as its admin: the host needs neither kubectl nor a context for
// the cluster in its kubeconfig. Each read is one docker exec that answers JSON.
sealed class ClusterKubectl(string dockerContext, string cluster)
{
    public static string[] Args(string dockerContext, string cluster, IReadOnlyList<string> kubectl) =>
    [
        "--context", dockerContext.Length > 0 ? dockerContext : "default", "exec", cluster + "-control-plane",
        "kubectl", "--kubeconfig", SharedStorage.AdminConfig, .. kubectl,
    ];

    // Several kinds at once, such as "pv,pvc", in every namespace.
    public async Task<string> Get(string kinds)
    {
        var (exit, output, error) = await SharedStorage.Docker(Args(dockerContext, cluster, ["get", kinds, "--all-namespaces", "--output", "json"]));
        if (exit != 0) throw new InvalidOperationException($"Could not read {kinds} from {cluster}: {error.Trim()}");
        return output;
    }

    // The objects of kubectl get's JSON: a List of items, or a single object.
    public static List<JsonElement> Items(JsonDocument document)
    {
        var root = document.RootElement;
        return root.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array
            ? [.. items.EnumerateArray()]
            : root.ValueKind == JsonValueKind.Object && root.TryGetProperty("kind", out _) ? [root] : [];
    }

    public static string? Text(JsonElement element, params string[] path)
    {
        foreach (var key in path)
            if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(key, out element)) return null;
        return element.ValueKind == JsonValueKind.String ? element.GetString() : null;
    }

    public static JsonElement? At(JsonElement element, params string[] path)
    {
        foreach (var key in path)
            if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(key, out element)) return null;
        return element;
    }
}
