using System.Text.Json.Nodes;

namespace Dockyard.Kind;

sealed record SavedUpgrade(string Cluster, string From, string To, string Folder);

sealed record SavedEntry(RestoreStep Step, string Kind, string? Namespace, string Name, string File, string? Manager)
{
    public string Title => Namespace is null ? $"{Kind} {Name}" : $"{Kind} {Namespace}/{Name}";
}

sealed record RestoreResult(int Created, int AlreadyThere, IReadOnlyList<string> NotApplied, IReadOnlyList<string> Notes, string? KeptIn)
{
    public IEnumerable<string> Lines(string cluster)
    {
        yield return $"Made again in {cluster}: {Created} objects{(AlreadyThere > 0 ? $", {AlreadyThere} {(AlreadyThere == 1 ? "was" : "were")} there already" : "")}";
        foreach (var note in Notes) yield return note;
        if (NotApplied.Count > 0)
        {
            yield return $"Did not apply ({NotApplied.Count}):";
            foreach (var line in NotApplied) yield return "  " + line;
        }
        if (KeptIn is not null) yield return $"What was saved stays in {KeptIn}: upgrading {cluster} again tries what did not apply once more; delete the folder to let it go.";
    }
}

// A cluster's own state, saved before an upgrade deletes it and put back once it is made again. It stays on disk until
// everything went back, so an upgrade that failed half way is run again from it rather than from the new, empty cluster.
sealed class ClusterBackup(string context, string cluster, Action<string>? onLine = null, string? root = null)
{
    const string NodeFolder = "/tmp/dockyard-restore";
    const string File = "backup.json";

    public static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Dockyard", "upgrades");

    string Folder => Path.Combine(root ?? Root, cluster);

    public static SavedUpgrade? Pending(string cluster, string? root = null)
    {
        var folder = Path.Combine(root ?? Root, cluster);
        var file = Path.Combine(folder, File);
        if (!System.IO.File.Exists(file)) return null;
        try
        {
            var o = JsonNode.Parse(System.IO.File.ReadAllText(file));
            return new SavedUpgrade(cluster, (string?)o?["from"] ?? "", (string?)o?["to"] ?? "", folder);
        }
        catch (System.Text.Json.JsonException) { return null; }
    }

    public async Task<SavedUpgrade> Save(string from, string to)
    {
        var shell = new ClusterShell(context, cluster);
        var partial = Folder + ".partial";
        if (Directory.Exists(partial)) Directory.Delete(partial, recursive: true);
        Directory.CreateDirectory(Path.Combine(partial, "objects"));
        Directory.CreateDirectory(Path.Combine(partial, "volumes"));
        List<string> stopped = [];
        try
        {
            onLine?.Invoke($"Saving what runs in {cluster}");
            var (objects, unread) = await ReadObjects(shell);
            var plan = BackupPlan.From(objects, BackupPlan.AddonReleases);
            var entries = new JsonArray();
            for (var i = 0; i < plan.Entries.Count; i++)
            {
                var e = plan.Entries[i];
                var name = $"{i:D5}.{(e.Yaml ? "yaml" : "json")}";
                await System.IO.File.WriteAllTextAsync(Path.Combine(partial, "objects", name), e.Content);
                entries.Add((JsonNode)new JsonObject { ["step"] = e.Step.ToString(), ["kind"] = e.Kind, ["namespace"] = e.Namespace, ["name"] = e.Name, ["file"] = name, ["manager"] = e.Manager });
            }
            foreach (var r in plan.Releases) onLine?.Invoke($"Helm release {r.Namespace}/{r.Name}: {r.Chart} {r.ChartVersion}, revision {r.Revision}");

            // The workloads stop first, so a database's files are copied as it left them, not while it writes.
            var volumes = new JsonArray();
            foreach (var node in plan.Volumes.Select(v => v.Node).Distinct())
            {
                onLine?.Invoke($"Stopping the containers on {node}, to copy its volumes");
                stopped.Add(node);
                var (exit, _, error) = await shell.Script(node, "systemctl stop kubelet && ids=$(crictl ps -q) && { [ -z \"$ids\" ] || crictl stop --timeout 30 $ids >/dev/null; }");
                if (exit != 0) throw new InvalidOperationException($"Could not stop the containers on {node}: {error.Trim()}");
            }
            foreach (var v in plan.Volumes)
            {
                onLine?.Invoke($"Copying volume {v.Volume} out of {v.Node}");
                var name = v.Volume + ".tar";
                await shell.ReadFolder(v.Node, v.Path, Path.Combine(partial, "volumes", name));
                volumes.Add((JsonNode)new JsonObject { ["volume"] = v.Volume, ["node"] = v.Node, ["path"] = v.Path, ["file"] = name });
            }

            var saved = new JsonObject
            {
                ["cluster"] = cluster,
                ["from"] = from,
                ["to"] = to,
                ["saved"] = DateTimeOffset.Now.ToString("O"),
                ["releases"] = new JsonArray(plan.Releases.Select(r => (JsonNode)new JsonObject
                {
                    ["name"] = r.Name, ["namespace"] = r.Namespace, ["revision"] = r.Revision, ["chart"] = r.Chart, ["version"] = r.ChartVersion,
                    ["values"] = JsonNode.Parse(r.Values),
                }).ToArray()),
                ["volumes"] = volumes,
                ["entries"] = entries,
                ["notes"] = new JsonArray(unread.Concat(plan.Notes).Select(n => (JsonNode)JsonValue.Create(n)).ToArray()),
            };
            await System.IO.File.WriteAllTextAsync(Path.Combine(partial, File), saved.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            if (Directory.Exists(Folder)) Directory.Delete(Folder, recursive: true);
            Directory.Move(partial, Folder);
            onLine?.Invoke($"Saved {plan.Entries.Count} objects, {plan.Releases.Count} Helm releases and {plan.Volumes.Count} node-local volumes in {Folder}");
            return new SavedUpgrade(cluster, from, to, Folder);
        }
        catch
        {
            foreach (var node in stopped) await shell.Script(node, "systemctl start kubelet");
            if (Directory.Exists(partial)) Directory.Delete(partial, recursive: true);
            throw;
        }
    }

    // Every object of every kind that can be listed and created, one kind at a time, so a kind whose API does not answer
    // costs only that kind.
    const string ListScript = """
        k() { kubectl --kubeconfig /etc/kubernetes/admin.conf "$@"; }
        for r in $(k api-resources --verbs=list,create -o name 2>/dev/null); do
          case "$r" in events|events.events.k8s.io|nodes|pods|leases.coordination.k8s.io|controllerrevisions.apps|replicasets.apps|endpointslices.discovery.k8s.io|csinodes.storage.k8s.io|volumeattachments.storage.k8s.io|certificatesigningrequests.certificates.k8s.io|ipaddresses.networking.k8s.io|servicecidrs.networking.k8s.io) continue;; esac
          if out=$(k get "$r" -A -o json 2>/tmp/dockyard-list-error); then printf '### ok %s\n%s\n' "$r" "$out"; else printf '### failed %s %s\n' "$r" "$(tr '\n' ' ' </tmp/dockyard-list-error)"; fi
        done
        rm -f /tmp/dockyard-list-error
        """;

    static async Task<(List<JsonObject> Objects, List<string> Unread)> ReadObjects(ClusterShell shell)
    {
        var (exit, output, error) = await shell.Script(shell.ControlPlane, ListScript.ReplaceLineEndings("\n"));
        if (exit != 0 || !output.Contains("### ok ")) throw new InvalidOperationException($"Could not read what runs in the cluster, so nothing was deleted: {error.Trim()}");
        return ParseListing(output);
    }

    internal static (List<JsonObject> Objects, List<string> Unread) ParseListing(string output)
    {
        List<JsonObject> objects = [];
        List<string> unread = [];
        string? resource = null;
        var body = new System.Text.StringBuilder();
        void Flush()
        {
            if (resource is null) return;
            try
            {
                if (JsonNode.Parse(body.ToString())?["items"] is JsonArray items) objects.AddRange(items.OfType<JsonObject>());
            }
            catch (System.Text.Json.JsonException) { unread.Add($"Could not read {resource}; those objects are not made again"); }
            (resource, body) = (null, new System.Text.StringBuilder());
        }
        // kubectl indents its JSON, so a line that starts with ### is always a heading.
        foreach (var line in output.ReplaceLineEndings("\n").Split('\n'))
        {
            if (line.StartsWith("### ", StringComparison.Ordinal))
            {
                Flush();
                if (line.StartsWith("### failed ", StringComparison.Ordinal)) unread.Add($"Could not read {line[11..].Trim()}; those objects are not made again");
                else if (line.StartsWith("### ok ", StringComparison.Ordinal)) resource = line[7..].Trim();
            }
            else if (resource is not null) body.Append(line).Append('\n');
        }
        Flush();
        return (objects, unread);
    }

    // kubectl create, so what the new cluster already has, from its add-ons or kind, stays as it is; applied server side
    // only under the field manager that had applied it before.
    const string CreateScript = """
        cd "$1" || exit 2
        k() { kubectl --kubeconfig /etc/kubernetes/admin.conf "$@"; }
        while IFS='|' read -r f ns m; do
          [ -n "$f" ] || continue
          set -- -f "$f"
          [ -z "$ns" ] || set -- -n "$ns" "$@"
          if [ -n "$m" ]; then out=$(k apply --server-side --force-conflicts --field-manager="$m" "$@" 2>&1); else out=$(k create "$@" 2>&1); fi
          if [ $? -eq 0 ]; then printf 'ok\t%s\n' "$f"
          else case "$out" in *AlreadyExists*|*"already exists"*) printf 'exists\t%s\n' "$f";; *) printf 'fail\t%s\t%s\n' "$f" "$(printf '%s' "$out" | tr '\n\t' '  ')";; esac; fi
        done
        """;

    public async Task<RestoreResult> Restore(TimeSpan? retryPause = null)
    {
        var shell = new ClusterShell(context, cluster);
        var saved = JsonNode.Parse(await System.IO.File.ReadAllTextAsync(Path.Combine(Folder, File)))!;
        var entries = (saved["entries"] as JsonArray ?? []).OfType<JsonObject>().Select(e => new SavedEntry(
            Enum.Parse<RestoreStep>((string?)e["step"] ?? ""), (string?)e["kind"] ?? "", (string?)e["namespace"], (string?)e["name"] ?? "", (string?)e["file"] ?? "", (string?)e["manager"])).ToList();
        var notes = (saved["notes"] as JsonArray ?? []).Select(n => (string?)n).OfType<string>().ToList();
        List<string> notApplied = [];

        // The files go back before any claim exists, so no workload starts on an empty volume. A volume already made again,
        // by an earlier try, is in use and keeps what it has now.
        foreach (var v in (saved["volumes"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var (volume, node, path) = ((string?)v["volume"] ?? "", (string?)v["node"] ?? "", (string?)v["path"] ?? "");
            if ((await shell.Kubectl("get", "persistentvolume", volume)).ExitCode == 0) continue;
            onLine?.Invoke($"Copying volume {volume} back into {node}");
            try { await shell.WriteFolder(node, path, Path.Combine(Folder, "volumes", (string?)v["file"] ?? "")); }
            catch (InvalidOperationException e) { notApplied.Add($"the files of volume {volume}: {e.Message}"); }
        }

        int created = 0, there = 0;
        var failed = new List<(SavedEntry Entry, string Error)>();
        await shell.CopyIn(Path.Combine(Folder, "objects"), shell.ControlPlane, NodeFolder);
        try
        {
            foreach (var step in Enum.GetValues<RestoreStep>())
            {
                var batch = entries.Where(e => e.Step == step).ToList();
                if (batch.Count == 0) continue;
                onLine?.Invoke($"Making {StepTitle(step)} again ({batch.Count})");
                var (c, t, f) = await Create(shell, batch);
                (created, there) = (created + c, there + t);
                failed.AddRange(f);
                if (step == RestoreStep.Crds)
                    await shell.Kubectl("wait", "--for=condition=established", "--timeout=60s", "crd", "--all");
            }
            // A webhook or a definition may need its pods first, which take a while to start: tried again while it helps.
            for (var idle = 0; failed.Count > 0 && idle < 4;)
            {
                onLine?.Invoke($"{failed.Count} did not apply yet; trying again");
                await Task.Delay(retryPause ?? TimeSpan.FromSeconds(15));
                var (c, t, f) = await Create(shell, failed.Select(x => x.Entry).ToList());
                (created, there) = (created + c, there + t);
                idle = f.Count < failed.Count ? 0 : idle + 1;
                failed = f;
            }
        }
        finally { await shell.Script(shell.ControlPlane, "rm -rf \"$1\"", [NodeFolder]); }

        notApplied.AddRange(failed.Select(x => $"{x.Entry.Title}: {x.Error}"));
        string? keptIn = Folder;
        if (notApplied.Count == 0)
        {
            Directory.Delete(Folder, recursive: true);
            keptIn = null;
        }
        return new RestoreResult(created, there, notApplied, notes, keptIn);
    }

    static string StepTitle(RestoreStep step) => step switch
    {
        RestoreStep.Crds => "the custom resource definitions",
        RestoreStep.ClusterScoped => "the namespaces, volumes and other cluster-wide objects",
        RestoreStep.Claims => "the volume claims",
        RestoreStep.HelmReleases => "the Helm releases",
        RestoreStep.Namespaced => "the other objects",
        _ => "the admission webhooks and policies",
    };

    static async Task<(int Created, int There, List<(SavedEntry Entry, string Error)> Failed)> Create(ClusterShell shell, List<SavedEntry> batch)
    {
        var index = string.Concat(batch.Select(e => $"{e.File}|{e.Namespace}|{e.Manager}\n"));
        var (exit, output, error) = await shell.Script(shell.ControlPlane, CreateScript.ReplaceLineEndings("\n"), [NodeFolder], index);
        if (exit != 0 && output.Length == 0) return (0, 0, batch.Select(e => (e, error.Trim())).ToList());
        var results = ParseResults(output);
        int created = 0, there = 0;
        List<(SavedEntry, string)> failed = [];
        foreach (var e in batch)
        {
            var (state, message) = results.TryGetValue(e.File, out var r) ? r : ("", "");
            if (state == "ok") created++;
            else if (state == "exists") there++;
            else failed.Add((e, message.Length > 0 ? message : exit != 0 ? error.Trim() : "not tried"));
        }
        return (created, there, failed);
    }

    internal static Dictionary<string, (string State, string Message)> ParseResults(string output) =>
        output.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Split('\t', 3))
            .Where(p => p.Length >= 2)
            .GroupBy(p => p[1])
            .ToDictionary(g => g.Key, g => (g.Last()[0], g.Last().ElementAtOrDefault(2)?.Trim() ?? ""));
}
