using System.Text.Json.Nodes;

namespace Dockyard.Dashboard.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "ClusterLifecycle")]
public sealed class ClusterBackupTests
{
    static JsonObject Json(string text) => (JsonObject)JsonNode.Parse(text)!;

    static string Fixture(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "tests", "Dockyard.Dashboard.Tests", "Fixtures"))) dir = dir.Parent;
        return File.ReadAllText(Path.Combine(dir!.FullName, "tests", "Dockyard.Dashboard.Tests", "Fixtures", name));
    }

    [Fact]
    public void Cleaning_drops_what_the_API_server_set()
    {
        var deployment = BackupPlan.Clean(Json("""
            {"apiVersion":"apps/v1","kind":"Deployment","metadata":{"name":"web","namespace":"shop","uid":"u","resourceVersion":"12","generation":3,
             "creationTimestamp":"2026-11-30T00:00:00Z","managedFields":[{}],"annotations":{"deployment.kubernetes.io/revision":"3","team":"a"}},
             "spec":{"replicas":2},"status":{"readyReplicas":2}}
            """));
        Assert.Equal("""{"apiVersion":"apps/v1","kind":"Deployment","metadata":{"name":"web","namespace":"shop","annotations":{"team":"a"}},"spec":{"replicas":2}}""", deployment.ToJsonString());

        var service = BackupPlan.Clean(Json("""{"kind":"Service","metadata":{"name":"web"},"spec":{"clusterIP":"10.96.1.2","clusterIPs":["10.96.1.2"],"healthCheckNodePort":30001,"ports":[{"port":80}]}}"""));
        Assert.Equal("""{"ports":[{"port":80}]}""", service["spec"]!.ToJsonString());
        var headless = BackupPlan.Clean(Json("""{"kind":"Service","metadata":{"name":"db"},"spec":{"clusterIP":"None","clusterIPs":["None"]}}"""));
        Assert.Equal("None", (string?)headless["spec"]!["clusterIP"]);

        var pv = BackupPlan.Clean(Json("""{"kind":"PersistentVolume","metadata":{"name":"pv1"},"spec":{"claimRef":{"name":"data","namespace":"shop","uid":"u","resourceVersion":"5"}}}"""));
        Assert.Equal("""{"name":"data","namespace":"shop"}""", pv["spec"]!["claimRef"]!.ToJsonString());

        var claim = BackupPlan.Clean(Json("""{"kind":"PersistentVolumeClaim","metadata":{"name":"data","annotations":{"pv.kubernetes.io/bind-completed":"yes","pv.kubernetes.io/bound-by-controller":"yes"}},"spec":{"volumeName":"pv1"}}"""));
        Assert.Null(claim["metadata"]!["annotations"]);
        Assert.Equal("pv1", (string?)claim["spec"]!["volumeName"]);

        var job = BackupPlan.Clean(Json("""{"kind":"Job","metadata":{"name":"once"},"spec":{"selector":{"matchLabels":{"controller-uid":"u"}},"template":{"metadata":{"labels":{"controller-uid":"u","job-name":"once","app":"x"}}}}}"""));
        Assert.Null(job["spec"]!["selector"]);
        Assert.Equal("""{"app":"x"}""", job["spec"]!["template"]!["metadata"]!["labels"]!.ToJsonString());

        var token = BackupPlan.Clean(Json("""{"kind":"Secret","type":"kubernetes.io/service-account-token","metadata":{"name":"t"},"data":{"token":"old"}}"""));
        Assert.Null(token["data"]);
    }

    static readonly string Objects = """
        [
          {"apiVersion":"v1","kind":"Namespace","metadata":{"name":"shop"}},
          {"apiVersion":"v1","kind":"Namespace","metadata":{"name":"kube-system"}},
          {"apiVersion":"apps/v1","kind":"Deployment","metadata":{"name":"web","namespace":"shop","managedFields":[{"manager":"kube-controller-manager","operation":"Update"},{"manager":"kustomize-controller","operation":"Apply"}]}},
          {"apiVersion":"v1","kind":"ConfigMap","metadata":{"name":"settings","namespace":"shop"}},
          {"apiVersion":"v1","kind":"ConfigMap","metadata":{"name":"kube-root-ca.crt","namespace":"shop"}},
          {"apiVersion":"v1","kind":"ConfigMap","metadata":{"name":"coredns","namespace":"kube-system"}},
          {"apiVersion":"apps/v1","kind":"ReplicaSet","metadata":{"name":"web-1","namespace":"shop","ownerReferences":[{"kind":"Deployment","name":"web"}]}},
          {"apiVersion":"v1","kind":"PersistentVolumeClaim","metadata":{"name":"data-db-0","namespace":"shop","ownerReferences":[{"kind":"StatefulSet","name":"db"}]},"spec":{"volumeName":"pvc-1"}},
          {"apiVersion":"v1","kind":"PersistentVolume","metadata":{"name":"pvc-1"},"spec":{"hostPath":{"path":"/var/local-path-provisioner/pvc-1_shop_data-db-0"},
            "nodeAffinity":{"required":{"nodeSelectorTerms":[{"matchExpressions":[{"key":"kubernetes.io/hostname","operator":"In","values":["dev-worker"]}]}]}}}},
          {"apiVersion":"v1","kind":"PersistentVolume","metadata":{"name":"pvc-2"},"spec":{"hostPath":{"path":"/var/dockyard-shared/shop/files/files"},
            "nodeAffinity":{"required":{"nodeSelectorTerms":[{"matchExpressions":[{"key":"kubernetes.io/hostname","operator":"In","values":["dev-worker"]}]}]}}}},
          {"apiVersion":"apiextensions.k8s.io/v1","kind":"CustomResourceDefinition","metadata":{"name":"widgets.example.com"}},
          {"apiVersion":"admissionregistration.k8s.io/v1","kind":"ValidatingWebhookConfiguration","metadata":{"name":"widgets"}},
          {"apiVersion":"rbac.authorization.k8s.io/v1","kind":"ClusterRole","metadata":{"name":"system:controller:foo"}},
          {"apiVersion":"rbac.authorization.k8s.io/v1","kind":"ClusterRole","metadata":{"name":"widget-reader"}},
          {"apiVersion":"storage.k8s.io/v1","kind":"StorageClass","metadata":{"name":"standard"}},
          {"apiVersion":"cert-manager.io/v1","kind":"ClusterIssuer","metadata":{"name":"dockyard"}},
          {"apiVersion":"apps/v1","kind":"Deployment","metadata":{"name":"traefik","namespace":"traefik","annotations":{"meta.helm.sh/release-name":"traefik","meta.helm.sh/release-namespace":"traefik"}}},
          {"apiVersion":"batch/v1","kind":"Job","metadata":{"name":"migrate","namespace":"shop"},"status":{"conditions":[{"type":"Complete","status":"True"}]}},
          {"apiVersion":"v1","kind":"Service","metadata":{"name":"web","namespace":"shop"},"spec":{"selector":{"app":"web"}}},
          {"apiVersion":"v1","kind":"Endpoints","metadata":{"name":"web","namespace":"shop"}},
          {"apiVersion":"v1","kind":"Endpoints","metadata":{"name":"outside","namespace":"shop"}},
          {"apiVersion":"v1","kind":"Endpoints","metadata":{"name":"kubernetes","namespace":"default"}}
        ]
        """;

    [Fact]
    public void A_plan_keeps_the_clusters_own_objects_in_restore_order()
    {
        var objects = JsonNode.Parse(Objects)!.AsArray().Select(o => (JsonObject)o!).ToList();
        objects.Add(Json(Fixture("helm-release-traefik.json")));
        var plan = BackupPlan.From(objects, BackupPlan.AddonReleases);

        Assert.Equal(
        [
            "Crds CustomResourceDefinition widgets.example.com",
            "ClusterScoped Namespace shop",
            "ClusterScoped PersistentVolume pvc-1",
            "ClusterScoped PersistentVolume pvc-2",
            "ClusterScoped ClusterRole widget-reader",
            "Claims PersistentVolumeClaim shop/data-db-0",
            "Namespaced ConfigMap shop/settings",
            "Namespaced Service shop/web",
            "Namespaced Deployment shop/web",
            "Namespaced Endpoints shop/outside",
            "Webhooks ValidatingWebhookConfiguration widgets",
        ], plan.Entries.Select(e => $"{e.Step} {e.Title}"));
        Assert.Equal("kustomize-controller", plan.Entries.Single(e => e.Title == "Deployment shop/web").Manager);
        Assert.Null(plan.Entries.Single(e => e.Title == "ConfigMap shop/settings").Manager);
        Assert.Equal([new NodeVolume("pvc-1", "dev-worker", "/var/local-path-provisioner/pvc-1_shop_data-db-0")], plan.Volumes);
        Assert.Contains("Job shop/migrate had finished and is not run again", plan.Notes);
        Assert.Empty(plan.Releases);
        Assert.DoesNotContain("ownerReferences", plan.Entries.Single(e => e.Kind == "PersistentVolumeClaim").Content);
    }

    [Fact]
    public void A_helm_release_is_read_from_its_secret_and_made_again_from_its_manifest()
    {
        var secret = Json(Fixture("helm-release-hello.json"));
        var release = HelmRelease.FromSecret(secret)!;
        Assert.Equal(("hello", "shop", 2, "deployed", "hello", "0.1.0"), (release.Name, release.Namespace, release.Revision, release.Status, release.Chart, release.ChartVersion));
        Assert.Equal("{\"replicaCount\":2}", release.Values);

        var deployment = Json("""{"apiVersion":"apps/v1","kind":"Deployment","metadata":{"name":"hello","namespace":"shop","annotations":{"meta.helm.sh/release-name":"hello","meta.helm.sh/release-namespace":"shop"}}}""");
        var plan = BackupPlan.From([secret, deployment], BackupPlan.AddonReleases);
        Assert.Equal([release], plan.Releases);
        var helm = plan.Entries.Where(e => e.Step == RestoreStep.HelmReleases).ToList();
        Assert.Equal("Secret", helm[0].Kind);
        Assert.DoesNotContain(plan.Entries, e => !e.Yaml && e.Kind == "Deployment");
        Assert.Contains(helm, e => e.Yaml && e.Kind == "Deployment" && e.Namespace == "shop" && e.Name == "hello" && e.Manager == "helm" && e.Content.Contains("replicas: 2"));
    }

    static JsonObject Release(string name, string manifest)
    {
        using var packed = new MemoryStream();
        using (var gzip = new System.IO.Compression.GZipStream(packed, System.IO.Compression.CompressionMode.Compress, leaveOpen: true))
            gzip.Write(System.Text.Encoding.UTF8.GetBytes(new JsonObject
            {
                ["name"] = name, ["namespace"] = "shop", ["version"] = 1, ["info"] = new JsonObject { ["status"] = "deployed" }, ["manifest"] = manifest,
            }.ToJsonString()));
        var release = Convert.ToBase64String(System.Text.Encoding.ASCII.GetBytes(Convert.ToBase64String(packed.ToArray())));
        return Json($$$"""{"apiVersion":"v1","kind":"Secret","type":"helm.sh/release.v1","metadata":{"name":"sh.helm.release.v1.{{{name}}}.v1","namespace":"shop"},"data":{"release":"{{{release}}}"}}""");
    }

    static JsonObject OfRelease(string kind, string name, string? ns, string rest = "")
    {
        var o = Json($$$"""{"kind":"{{{kind}}}","metadata":{"name":"{{{name}}}","annotations":{"meta.helm.sh/release-name":"app","meta.helm.sh/release-namespace":"shop"}}{{{rest}}}}""");
        if (ns is not null) o["metadata"]!["namespace"] = ns;
        return o;
    }

    [Fact]
    public void What_a_release_made_outside_the_objects_its_manifest_names_is_saved_as_it_runs()
    {
        const string volume = ""","spec":{"hostPath":{"path":"/data/own"},"nodeAffinity":{"required":{"nodeSelectorTerms":[{"matchExpressions":[{"key":"kubernetes.io/hostname","operator":"In","values":["dev-worker"]}]}]}}}""";
        var secret = Release("app", """
            ---
            # Source: app/templates/config.yaml
            kind: ConfigMap
            metadata:
              name: named
            ---
            # Source: app/templates/volume.yaml
            kind: PersistentVolume
            metadata:
              name: own
            ---
            # Source: app/templates/monitors.yaml
            kind: List
            items:
            - kind: ConfigMap
              metadata:
                name: listed
            ---
            # Source: app/templates/twice.yaml
            kind: Deployment
            metadata:
              name: twice
              labels:
                app: a
                app: a
            """);
        var broken = Json("""{"kind":"Secret","type":"helm.sh/release.v1","metadata":{"name":"sh.helm.release.v1.lost.v1","namespace":"shop"},"data":{"release":"bm9uc2Vuc2U="}}""");
        var hook = Json("""{"kind":"Secret","metadata":{"name":"from-hook","namespace":"shop","annotations":{"helm.sh/hook":"pre-install"}}}""");
        var addonHook = Json("""{"kind":"Role","metadata":{"name":"check","namespace":"traefik","annotations":{"helm.sh/hook":"post-install"}}}""");
        var plan = BackupPlan.From(
            [secret, OfRelease("ConfigMap", "named", "shop"), OfRelease("PersistentVolume", "own", null, volume), OfRelease("ConfigMap", "listed", "shop"), OfRelease("RoleBinding", "listed", "kube-system"),
             OfRelease("Deployment", "twice", "shop"), OfRelease("Secret", "kept-from-before", "shop"), broken, hook, addonHook], BackupPlan.AddonReleases);

        Assert.Equal(["ConfigMap shop/listed", "Deployment shop/twice", "RoleBinding kube-system/listed", "Secret shop/from-hook", "Secret shop/kept-from-before", "Secret shop/sh.helm.release.v1.lost.v1"],
            plan.Entries.Where(e => e.Step == RestoreStep.Namespaced).Select(e => e.Title).Order(StringComparer.Ordinal));
        Assert.Equal("helm", plan.Entries.Single(e => e.Title == "ConfigMap shop/listed").Manager);
        Assert.Single(plan.Entries, e => e.Name == "named");
        Assert.Equal([new NodeVolume("own", "dev-worker", "/data/own")], plan.Volumes);
        Assert.Contains(plan.Notes, n => n.Contains("app/templates/monitors.yaml"));
        Assert.Contains(plan.Notes, n => n.Contains("app/templates/twice.yaml"));
        Assert.Contains(plan.Notes, n => n.Contains("sh.helm.release.v1.lost.v1"));
    }

    [Fact]
    public void A_manifest_is_split_into_its_documents()
    {
        var documents = BackupPlan.Documents("---\n# Source: a/templates/sa.yaml\napiVersion: v1\nkind: ServiceAccount\nmetadata:\n  name: a\n---\n# Source: a/templates/empty.yaml\n---\napiVersion: v1\nkind: ConfigMap\nmetadata:\n  name: b\n  namespace: other\n").ToList();
        Assert.Equal(2, documents.Count);
        Assert.Equal(("ServiceAccount", null, "a"), BackupPlan.Identify(documents[0]));
        Assert.Equal(("ConfigMap", "other", "b"), BackupPlan.Identify(documents[1]));
    }

    [Fact]
    public void The_listing_and_the_results_are_read_per_kind_and_per_file()
    {
        var (objects, unread) = ClusterBackup.ParseListing(
            "### ok configmaps\n{\n  \"kind\": \"List\",\n  \"items\": [{\"kind\":\"ConfigMap\",\"metadata\":{\"name\":\"a\"},\"data\":{\"readme\":\"### ok not a heading\\n\"}}]\n}\n"
            + "### failed widgets.example.com the server is gone\n### ok gadgets.example.com\nnot json\n");
        Assert.Equal("a", (string?)objects.Single()["metadata"]!["name"]);
        Assert.Equal(["Could not read widgets.example.com the server is gone; those objects are not made again", "Could not read gadgets.example.com; those objects are not made again"], unread);

        var results = ClusterBackup.ParseResults("ok\t00001.json\nexists\t00002.yaml\nfail\t00003.json\tError from server: no\n");
        Assert.Equal(("ok", ""), results["00001.json"]);
        Assert.Equal(("exists", ""), results["00002.yaml"]);
        Assert.Equal(("fail", "Error from server: no"), results["00003.json"]);
    }

    [Fact]
    public void A_saved_upgrade_is_found_until_it_is_put_back()
    {
        var root = Directory.CreateTempSubdirectory("dockyard-upgrades-").FullName;
        try
        {
            Assert.Null(ClusterBackup.Pending("dev", root));
            Directory.CreateDirectory(Path.Combine(root, "dev.partial"));
            Assert.Null(ClusterBackup.Pending("dev", root));
            Directory.CreateDirectory(Path.Combine(root, "dev"));
            File.WriteAllText(Path.Combine(root, "dev", "backup.json"), """{"from":"v1.35.8","to":"v1.36.4"}""");
            Assert.Equal(new SavedUpgrade("dev", "v1.35.8", "v1.36.4", Path.Combine(root, "dev")), ClusterBackup.Pending("dev", root));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void What_did_not_apply_is_listed_and_the_saved_state_named()
    {
        var lines = new RestoreResult(10, 2, ["Widget shop/a: no matches for kind"], ["Job shop/migrate had finished and is not run again"], @"C:\saved\dev").Lines("dev").ToList();
        Assert.Equal("Made again in dev: 10 objects, 2 were there already", lines[0]);
        Assert.Contains("  Widget shop/a: no matches for kind", lines);
        Assert.Contains(lines, l => l.StartsWith(@"What was saved stays in C:\saved\dev", StringComparison.Ordinal));
    }
}
