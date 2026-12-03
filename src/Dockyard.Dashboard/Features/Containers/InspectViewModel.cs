using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Parts.Files;
using Dockyard.Engine;

namespace Dockyard.Dashboard.Features.Containers;

// hostFolder: where a bind mount's source is on this computer, or null when it is not on this computer. scope: which
// values can name paths on this computer; by default none do.
sealed class InspectViewModel(ContainerInspect c, Func<string, string?>? hostFolder = null, HostPathScope scope = default)
{
    public IReadOnlyList<InspectSection> Sections { get; } = Build(c, hostFolder ?? (_ => null));

    static List<InspectSection> Build(ContainerInspect c, Func<string, string?> hostFolder)
    {
        var command = string.Join(' ', (c.Config.Entrypoint ?? []).Concat(c.Config.Cmd ?? []));
        List<InspectSection> sections =
        [
            new("General",
            [
                new("ID", c.Id),
                new("Image", c.Config.Image),
                new("Command", command),
                new("Status", c.State.Health is { } h ? $"{c.State.Status} ({h.Status})" : c.State.Status),
                new("Created", c.Created),
                new("Restart policy", c.HostConfig.RestartPolicy?.Name is { Length: > 0 } r ? r : "no"),
                .. (c.Config.WorkingDir is { Length: > 0 } wd ? new[] { new KeyValue("Working dir", wd) } : []),
            ]),
        ];

        var ports = (c.NetworkSettings.Ports ?? [])
            .SelectMany(p => (p.Value ?? []).Select(b => new KeyValue(p.Key, $"{(b.HostIp is "" or "0.0.0.0" ? "*" : b.HostIp)}:{b.HostPort}")))
            .DistinctBy(k => (k.Key, k.Value.TrimStart('*', ':', '[', ']')))
            .ToList();
        if (ports.Count > 0) sections.Add(new("Ports", ports));

        var env = (c.Config.Env ?? []).Select(e =>
        {
            var eq = e.IndexOf('=');
            return eq < 0 ? new KeyValue(e, "") : new KeyValue(e[..eq], e[(eq + 1)..]);
        }).ToList();
        if (env.Count > 0) sections.Add(new("Environment", env));

        var mounts = c.Mounts.Select(m => Mount(m, hostFolder)).ToList();
        if (mounts.Count > 0) sections.Add(new("Mounts", mounts));

        var networks = (c.NetworkSettings.Networks ?? []).Select(n => new KeyValue(n.Key, n.Value.IPAddress)).ToList();
        if (networks.Count > 0) sections.Add(new("Networks", networks));

        var labels = (c.Config.Labels ?? []).OrderBy(l => l.Key).Select(l => new KeyValue(l.Key, l.Value)).ToList();
        if (labels.Count > 0) sections.Add(new("Labels", labels));

        return sections;
    }

    // Where the container's own paths can be: not the ports, networks or the sources of its mounts, which are not in it.
    static readonly string[] PathSections = ["General", "Environment", "Labels"];
    const string FolderTip = "Open this folder in the Files tab";
    const string FileTip = "Open a copy in your editor. Changes to the copy are not written back into the container.";
    const string HostFolderTip = "Open this folder on this computer";
    const string HostFileTip = "Open this file in your editor on this computer";
    const string ProgramTip = "Open the folder this is in on this computer";

    IReadOnlyDictionary<string, bool> inContainer = new Dictionary<string, bool>();
    IReadOnlyDictionary<string, HostItem> here = new Dictionary<string, HostItem>();

    // Compose's project labels name paths where compose ran, never in the container.
    IEnumerable<KeyValue> PathValues => Sections.Where(s => PathSections.Contains(s.Title))
        .SelectMany(s => s.Items.Where(i => s.Title != "Labels" || !HostPaths.ComposeLabels.Contains(i.Key)));
    IEnumerable<KeyValue> MountPoints => Sections.Where(s => s.Title == "Mounts").SelectMany(s => s.Items);
    IEnumerable<KeyValue> Linkable => Sections.Where(s => PathSections.Contains(s.Title)).SelectMany(s => s.Items);

    IReadOnlyList<PathLinks.Span> HostSpans(KeyValue item)
    {
        var section = Sections.First(s => s.Items.Contains(item)).Title;
        var compose = section == "Labels" && HostPaths.ComposeLabels.Contains(item.Key);
        return (compose && scope.ComposeLabels) || (!compose && scope.DrivePaths && section is "Labels" or "Environment")
            ? HostPaths.Find(item.Value, scope.Host)
            : [];
    }

    // Every absolute path in the details that may be a file or folder in the container, to ask the engine about.
    public IEnumerable<string> Paths() =>
        PathValues.SelectMany(i => PathLinks.Find(i.Value)).Select(s => s.Path).Concat(MountPoints.Select(i => Trimmed(i.Key)));

    // Every path in the details that may be on this computer, to look for here.
    public IEnumerable<string> PathsHere() => Linkable.SelectMany(HostSpans).Select(s => s.Path);

    // Only the paths found there become links: by path, whether it is a folder.
    public void ShowPaths(IReadOnlyDictionary<string, bool> found)
    {
        inContainer = found;
        ShowLinks();
        foreach (var item in MountPoints)
            if (found.TryGetValue(Trimmed(item.Key), out var folder)) item.KeyParts = [new TextPart(item.Key, Link(Trimmed(item.Key), folder), folder ? FolderTip : FileTip)];
    }

    // Only the paths found on this computer become links to it.
    public void ShowPathsHere(IReadOnlyDictionary<string, HostItem> found)
    {
        here = found;
        ShowLinks();
    }

    void ShowLinks()
    {
        var container = PathValues.ToHashSet();
        foreach (var item in Linkable)
            if (Linked(item, container.Contains(item)) is { } parts) item.Parts = parts;
    }

    // A path on this computer wins over a container path in the same place; a whole value over the entries in it.
    IReadOnlyList<TextPart>? Linked(KeyValue item, bool container)
    {
        var value = item.Value;
        List<(PathLinks.Span Span, TextPart Part)> links = [];
        foreach (var span in HostSpans(item))
            if (here.TryGetValue(span.Path, out var what)) Add(span, HostLink(span, what));
        if (container)
            foreach (var span in PathLinks.Find(value))
                if (inContainer.TryGetValue(span.Path, out var folder))
                    Add(span, new TextPart(value.Substring(span.Start, span.Length), Link(span.Path, folder), folder ? FolderTip : FileTip));
        if (links.Count == 0) return null;

        List<TextPart> parts = [];
        var at = 0;
        foreach (var (span, part) in links.OrderBy(l => l.Span.Start))
        {
            if (span.Start > at) parts.Add(new TextPart(value[at..span.Start]));
            parts.Add(part);
            at = span.Start + span.Length;
        }
        if (at < value.Length) parts.Add(new TextPart(value[at..]));
        return parts;

        void Add(PathLinks.Span span, TextPart part)
        {
            if (!links.Any(l => span.Start < l.Span.Start + l.Span.Length && l.Span.Start < span.Start + span.Length)) links.Add((span, part));
        }

        TextPart HostLink(PathLinks.Span span, HostItem what) => new(value.Substring(span.Start, span.Length), what switch
        {
            HostItem.Folder => new ContainerLink(ContainerLinkKind.HostFolder, span.Path),
            HostItem.File => new ContainerLink(ContainerLinkKind.HostFile, span.Path),
            _ => new ContainerLink(ContainerLinkKind.HostFolder, Path.GetDirectoryName(span.Path) ?? span.Path),
        }, what switch { HostItem.Folder => HostFolderTip, HostItem.File => HostFileTip, _ => ProgramTip });
    }

    static ContainerLink Link(string path, bool folder) => new(folder ? ContainerLinkKind.Folder : ContainerLinkKind.File, path);

    static string Trimmed(string path) => path.Length > 1 ? path.TrimEnd('/') : path;

    static KeyValue Mount(MountPoint m, Func<string, string?> hostFolder)
    {
        var source = m.Type == "volume" ? m.Name ?? "" : m.Source;
        var rest = $" ({m.Type}, {(m.RW ? "rw" : "ro")})";
        TextPart first = m.Type switch
        {
            "volume" when source.Length > 0 => new(source, new ContainerLink(ContainerLinkKind.Volume, source), "Open this volume's files under Volumes"),
            "bind" when hostFolder(source) is { } folder => new(source, new ContainerLink(ContainerLinkKind.HostFolder, folder), $"Open {folder} on this computer"),
            _ => new(source),
        };
        return new KeyValue(m.Destination, source + rest, [first, new TextPart(rest)]);
    }

    // What each mount point is, for the Files tab: the same click-through as the Mounts section.
    public static IReadOnlyDictionary<string, (string Text, string Tip, ContainerLink? Link)> MountMarks(ContainerInspect c, Func<string, string?> hostFolder)
    {
        var marks = new Dictionary<string, (string, string, ContainerLink?)>(StringComparer.Ordinal);
        foreach (var m in c.Mounts)
        {
            var destination = m.Destination.Length > 1 ? m.Destination.TrimEnd('/') : m.Destination;
            marks[destination] = Mount(m, hostFolder).Parts[0] switch
            {
                { Link: ContainerLink { Kind: ContainerLinkKind.Volume } link } => ($"volume: {link.Target}", "Open this volume's files under Volumes", link),
                { Link: ContainerLink link } => ($"bind: {m.Source}", $"Open {link.Target} on this computer", link),
                { Text: { Length: > 0 } text } => ($"{m.Type}: {text}", $"A {m.Type} mount that is not on this computer", null),
                _ => (m.Type, m.Type == "tmpfs" ? "In memory only: gone when the container stops" : $"A {m.Type} mount", null),
            };
        }
        return marks;
    }
}
