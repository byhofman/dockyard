using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using YamlDotNet.RepresentationModel;

namespace Dockyard.Kind;

sealed partial record BackupPlan(IReadOnlyList<BackupEntry> Entries, IReadOnlyList<HelmRelease> Releases, IReadOnlyList<NodeVolume> Volumes, IReadOnlyList<string> Notes)
{
    public static readonly IReadOnlyList<string> SystemNamespaces = ["kube-system", "kube-public", "kube-node-lease", "local-path-storage"];

    // What the cluster's definition brings back by itself: kind's own storage class and the objects Dockyard's add-ons
    // make outside Helm.
    static readonly HashSet<(string Kind, string? Namespace, string Name)> Dockyard =
    [
        ("StorageClass", null, "standard"), ("StorageClass", null, SharedStorage.ClassName), ("StorageClass", null, NfsStorage.ClassName),
        ("ClusterIssuer", null, CertManager.IssuerName), ("Secret", "cert-manager", "dockyard-cluster-ca"),
        ("ServiceAccount", Headlamp.Namespace, Headlamp.Account), ("ClusterRoleBinding", null, Headlamp.Account), ("Ingress", Headlamp.Namespace, "headlamp"),
        ("Service", VictoriaMetrics.Namespace, "prometheus-server"),
        ("Namespace", null, ExternalDns.Namespace), ("ServiceAccount", ExternalDns.Namespace, "external-dns"), ("ClusterRole", null, "external-dns"),
        ("ClusterRoleBinding", null, "external-dns"), ("Deployment", ExternalDns.Namespace, "external-dns"),
    ];

    public static IEnumerable<(string Release, string Namespace)> AddonReleases =>
        ClusterAddons.All.Append(NfsStorage.Driver).Select(a => (a.Release, a.Namespace));

    // From every object the cluster lists, what to make again and in which step. Objects a controller owns come back from
    // their owner, Helm's from their release's manifest; a claim is kept even when owned, since its volume holds the data.
    // What the manifest does not name one by one (a List, a document YamlDotNet refuses, an object an earlier revision
    // left behind) is saved as it runs.
    public static BackupPlan From(IReadOnlyList<JsonObject> objects, IEnumerable<(string Release, string Namespace)> addonReleases)
    {
        var addons = addonReleases.ToHashSet();
        var addonNamespaces = addons.Select(a => a.Namespace).ToHashSet();
        var revisions = objects.Where(HelmRelease.IsReleaseSecret).Select(o => (Secret: o, Release: HelmRelease.FromSecret(o)))
            .Where(r => r.Release is not null).ToList();
        var known = revisions.Select(r => (r.Release!.Name, r.Release.Namespace)).ToHashSet();
        var notes = new List<string>();
        var entries = new List<BackupEntry>();
        var releases = new List<HelmRelease>();
        var inManifest = new HashSet<(string Release, string ReleaseNamespace, string Kind, string Name, string? Namespace)>();
        var undeployed = new HashSet<(string, string)>();
        foreach (var group in revisions.GroupBy(r => (r.Release!.Name, r.Release.Namespace)))
        {
            if (addons.Contains(group.Key)) continue;
            var deployed = group.Where(r => r.Release!.Status == "deployed").MaxBy(r => r.Release!.Revision);
            if (deployed.Release is not { } release)
            {
                notes.Add($"Helm release {group.Key.Namespace}/{group.Key.Name} has no deployed revision and is not made again");
                undeployed.Add(group.Key);
                continue;
            }
            releases.Add(release);
            foreach (var (secret, _) in group.OrderBy(r => r.Release!.Revision))
                entries.Add(Entry(RestoreStep.HelmReleases, secret));
            foreach (var document in Documents(release.Manifest))
            {
                if (Identify(document) is not var (kind, ns, name))
                {
                    notes.Add($"Helm release {release.Namespace}/{release.Name}: {Source(document)} does not name one object, so what it made is saved as it runs; a Pod of its own is not made again");
                    continue;
                }
                inManifest.Add((release.Name, release.Namespace, kind, name, ns ?? release.Namespace));
                inManifest.Add((release.Name, release.Namespace, kind, name, null));
                entries.Add(new BackupEntry(kind == "CustomResourceDefinition" ? RestoreStep.Crds : RestoreStep.HelmReleases, kind, ns ?? release.Namespace, name, document, Yaml: true, Manager: "helm"));
            }
        }

        var selectors = objects.Where(o => Kind(o) == "Service" && o["spec"]?["selector"] is JsonObject { Count: > 0 })
            .Select(o => (Namespace(o), Name(o))).ToHashSet();
        var volumes = new List<NodeVolume>();
        foreach (var o in objects)
        {
            var (kind, ns, name) = (Kind(o), Namespace(o), Name(o));
            if (HelmRelease.IsReleaseSecret(o))
            {
                if (HelmRelease.FromSecret(o) is not null) continue;
                notes.Add($"Helm's Secret {ns}/{name} could not be read and is saved as it is; its objects are saved as they run");
            }
            var owner = ReleaseOf(o) is { } r && known.Contains(r) ? r : ((string Name, string Namespace)?)null;
            if (owner is { } release)
            {
                if (addons.Contains(release) || undeployed.Contains(release)) continue;
                if (inManifest.Contains((release.Name, release.Namespace, kind, name, ns)))
                {
                    if (kind == "PersistentVolume" && NodeLocal(o) is { } own) volumes.Add(own);
                    continue;
                }
            }
            if (Skip(o, kind, ns, name, owner is not null, addonNamespaces, selectors)) continue;
            if (kind == "Job" && Finished(o))
            {
                notes.Add($"Job {ns}/{name} had finished and is not run again");
                continue;
            }
            if (kind == "PersistentVolume" && NodeLocal(o) is { } volume) volumes.Add(volume);
            entries.Add(Entry(StepOf(kind, ns), o) is var entry && owner is not null ? entry with { Manager = "helm" } : entry);
        }
        return new BackupPlan(Order(entries), releases, volumes, notes);
    }

    static BackupEntry Entry(RestoreStep step, JsonObject o) => new(step, Kind(o), Namespace(o), Name(o), Clean(o).ToJsonString(),
        Manager: (o["metadata"]?["managedFields"] as JsonArray ?? []).Where(m => (string?)m?["operation"] == "Apply").Select(m => (string?)m?["manager"]).FirstOrDefault(m => m is { Length: > 0 }));

    static string Kind(JsonObject o) => (string?)o["kind"] ?? "";
    static string? Namespace(JsonObject o) => (string?)o["metadata"]?["namespace"];
    static string Name(JsonObject o) => (string?)o["metadata"]?["name"] ?? "";
    static string? Annotation(JsonObject o, string key) => (string?)o["metadata"]?["annotations"]?[key];
    static string? Label(JsonObject o, string key) => (string?)o["metadata"]?["labels"]?[key];

    static (string Name, string Namespace)? ReleaseOf(JsonObject o) =>
        Annotation(o, "meta.helm.sh/release-name") is { } release ? (release, Annotation(o, "meta.helm.sh/release-namespace") ?? "") : null;

    static string Source(string document) =>
        document.Split('\n').FirstOrDefault(l => l.StartsWith("# Source: ", StringComparison.Ordinal))?[10..].Trim() ?? "a document of its manifest";

    static bool Skip(JsonObject o, string kind, string? ns, string name, bool ofRelease, HashSet<string> addonNamespaces, HashSet<(string?, string)> selectors)
    {
        if (ns is not null && SystemNamespaces.Contains(ns) && !ofRelease) return true;
        if (Dockyard.Contains((kind, ns, name))) return true;
        if (kind != "PersistentVolumeClaim" && o["metadata"]?["ownerReferences"] is JsonArray { Count: > 0 }) return true;
        // Helm keeps no record of what a hook made, so it is saved as it runs, but for what an add-on's hooks made.
        if (Annotation(o, "helm.sh/hook") is not null && ns is not null && addonNamespaces.Contains(ns)) return true;
        return kind switch
        {
            "Namespace" => name == "default" || SystemNamespaces.Contains(name),
            "Service" or "Endpoints" when ns == "default" && name == "kubernetes" => true,
            "ConfigMap" => name == "kube-root-ca.crt",
            "ServiceAccount" => name == "default",
            "Endpoints" => selectors.Contains((ns, name)),
            "EndpointSlice" => Label(o, "endpointslice.kubernetes.io/managed-by") is not null,
            "Event" or "Lease" or "Node" or "Pod" or "ReplicaSet" or "ControllerRevision" or "CSINode" or "VolumeAttachment"
                or "CertificateSigningRequest" or "IPAddress" or "ServiceCIDR" or "ComponentStatus" => true,
            "ClusterRole" or "ClusterRoleBinding" => name.StartsWith("system:", StringComparison.Ordinal) || name.StartsWith("kubeadm:", StringComparison.Ordinal)
                || Label(o, "kubernetes.io/bootstrapping") == "rbac-defaults" || name is "kindnet" or "local-path-provisioner-role" or "local-path-provisioner-bind",
            "PriorityClass" => name.StartsWith("system-", StringComparison.Ordinal),
            "APIService" => o["spec"]?["service"] is null,
            "FlowSchema" or "PriorityLevelConfiguration" => Annotation(o, "apf.kubernetes.io/autoupdate-spec") is not null,
            _ => false,
        };
    }

    static bool Finished(JsonObject job) => job["status"]?["conditions"] is JsonArray conditions
        && conditions.Any(c => (string?)c?["type"] is "Complete" or "Failed" && (string?)c?["status"] == "True");

    static RestoreStep StepOf(string kind, string? ns) => kind switch
    {
        "CustomResourceDefinition" => RestoreStep.Crds,
        "PersistentVolumeClaim" => RestoreStep.Claims,
        "MutatingWebhookConfiguration" or "ValidatingWebhookConfiguration" or "ValidatingAdmissionPolicy" or "ValidatingAdmissionPolicyBinding"
            or "MutatingAdmissionPolicy" or "MutatingAdmissionPolicyBinding" => RestoreStep.Webhooks,
        _ => ns is null ? RestoreStep.ClusterScoped : RestoreStep.Namespaced,
    };

    // Helm's install order, so what a workload refers to is there when it starts.
    static readonly string[] KindOrder =
    [
        "Namespace", "NetworkPolicy", "ResourceQuota", "LimitRange", "PodDisruptionBudget", "ServiceAccount", "Secret", "ConfigMap",
        "StorageClass", "PersistentVolume", "PersistentVolumeClaim", "CustomResourceDefinition", "ClusterRole", "ClusterRoleBinding",
        "Role", "RoleBinding", "Service", "DaemonSet", "Pod", "ReplicationController", "ReplicaSet", "Deployment", "HorizontalPodAutoscaler",
        "StatefulSet", "Job", "CronJob", "IngressClass", "Ingress", "APIService",
    ];

    static int Rank(string kind) => Array.IndexOf(KindOrder, kind) is var i and >= 0 ? i : KindOrder.Length;

    public static IReadOnlyList<BackupEntry> Order(IEnumerable<BackupEntry> entries) =>
        entries.Select((e, i) => (e, i)).OrderBy(x => x.e.Step).ThenBy(x => Rank(x.e.Kind)).ThenBy(x => x.i).Select(x => x.e).ToList();

    static readonly string[] ServerMetadata =
        ["uid", "resourceVersion", "generation", "creationTimestamp", "managedFields", "selfLink", "deletionTimestamp", "deletionGracePeriodSeconds", "ownerReferences"];

    static readonly string[] ServerAnnotations = ["deployment.kubernetes.io/revision", "pv.kubernetes.io/bind-completed", "pv.kubernetes.io/bound-by-controller"];

    static readonly string[] JobLabels = ["controller-uid", "batch.kubernetes.io/controller-uid", "job-name", "batch.kubernetes.io/job-name"];

    // A copy without what the API server sets, so it can be created in another cluster.
    public static JsonObject Clean(JsonObject source)
    {
        var o = (JsonObject)source.DeepClone();
        o.Remove("status");
        if (o["metadata"] is JsonObject metadata)
        {
            foreach (var key in ServerMetadata) metadata.Remove(key);
            if (metadata["annotations"] is JsonObject annotations)
            {
                foreach (var key in ServerAnnotations) annotations.Remove(key);
                if (annotations.Count == 0) metadata.Remove("annotations");
            }
        }
        var spec = o["spec"] as JsonObject;
        switch (Kind(o))
        {
            case "Service" when spec is not null:
                if ((string?)spec["clusterIP"] != "None")
                {
                    spec.Remove("clusterIP");
                    spec.Remove("clusterIPs");
                }
                spec.Remove("healthCheckNodePort");
                break;
            case "PersistentVolume" when (spec is null ? null : spec["claimRef"]) is JsonObject claim:
                claim.Remove("uid");
                claim.Remove("resourceVersion");
                break;
            case "Job" when spec is not null:
                spec.Remove("selector");
                if (spec["template"]?["metadata"]?["labels"] is JsonObject labels)
                    foreach (var key in JobLabels) labels.Remove(key);
                break;
            case "Secret" when (string?)o["type"] == "kubernetes.io/service-account-token":
                o.Remove("data");
                break;
            case "Namespace":
                o.Remove("spec");
                break;
        }
        return o;
    }

    // The volume's folder and its node, for a local or hostPath volume that is not on the shared host folder.
    public static NodeVolume? NodeLocal(JsonObject pv)
    {
        var path = (string?)pv["spec"]?["hostPath"]?["path"] ?? (string?)pv["spec"]?["local"]?["path"];
        if (path is null || path == SharedStorage.NodePath || path.StartsWith(SharedStorage.NodePath + "/", StringComparison.Ordinal)) return null;
        var node = (pv["spec"]?["nodeAffinity"]?["required"]?["nodeSelectorTerms"] as JsonArray ?? [])
            .SelectMany(t => t?["matchExpressions"] as JsonArray ?? [])
            .Where(e => (string?)e?["key"] == "kubernetes.io/hostname")
            .Select(e => (string?)(e?["values"] as JsonArray)?.FirstOrDefault())
            .FirstOrDefault(n => n is not null);
        return node is null ? null : new NodeVolume(Name(pv), node, path);
    }

    // The documents of a rendered manifest; Helm separates them with --- and heads each with a # Source comment.
    public static IEnumerable<string> Documents(string manifest) =>
        DocumentSeparator().Split(manifest.ReplaceLineEndings("\n")).Select(d => d.Trim('\n')).Where(d => d.Split('\n').Any(l => l.Trim().Length > 0 && !l.TrimStart().StartsWith('#')));

    public static (string Kind, string? Namespace, string Name)? Identify(string document)
    {
        var stream = new YamlStream();
        try { stream.Load(new StringReader(document)); }
        catch (YamlDotNet.Core.YamlException) { return null; }
        if (stream.Documents.FirstOrDefault()?.RootNode is not YamlMappingNode root) return null;
        static string? Scalar(YamlMappingNode? map, string key) =>
            map is not null && map.Children.TryGetValue(new YamlScalarNode(key), out var v) && v is YamlScalarNode s ? s.Value : null;
        var metadata = root.Children.TryGetValue(new YamlScalarNode("metadata"), out var m) ? m as YamlMappingNode : null;
        return Scalar(root, "kind") is { } kind && Scalar(metadata, "name") is { } name ? (kind, Scalar(metadata, "namespace"), name) : null;
    }

    [GeneratedRegex(@"(?m)^---[ \t]*$")]
    private static partial Regex DocumentSeparator();
}
