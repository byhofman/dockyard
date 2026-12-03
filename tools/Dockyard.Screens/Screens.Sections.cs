using System.Globalization;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Styling;
using Avalonia.Threading;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Features.Builds;
using Dockyard.Dashboard.Features.Clusters;
using Dockyard.Dashboard.Features.Containers;
using Dockyard.Dashboard.Features.Resources;
using Dockyard.Dashboard.Parts.Logs;
using Dockyard.Dashboard.Sections;
using Dockyard.Dashboard.Shell;
using Dockyard.Dashboard.Store;
using Dockyard.Engine;
using Dockyard.Engine.Transport;
using Dockyard.Dashboard;
using Dockyard.Dashboard.Tests;
using static Dockyard.Dashboard.Tests.Fictive;

namespace Dockyard.Screens;

// The other sections in the real window, over an engine that answers the Docker API from fixtures and never opens a socket:
// a compose project, a kind cluster, images, volumes, networks, the build history and the disk. Each in light and dark,
// at the window's default and its minimum size.
static partial class Screens
{
    sealed class FixtureEngine : HttpMessageHandler
    {
        readonly Dictionary<string, string> answers = [];

        public FixtureEngine Answer(string path, string json)
        {
            answers[path] = json;
            return this;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.PathAndQuery.TrimStart('/');
            if (path == "_ping")
            {
                var ping = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("OK") };
                ping.Headers.Add("Api-Version", "1.51");
                ping.Headers.Add("Ostype", "linux");
                return Task.FromResult(ping);
            }
            path = path[(path.IndexOf('/') + 1)..];
            var key = answers.Keys.FirstOrDefault(k => path == k || path.StartsWith(k + "?", StringComparison.Ordinal));
            return Task.FromResult(key is null
                ? new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{\"message\":\"not here\"}", Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answers[key], Encoding.UTF8, "application/json") });
        }
    }

    const string Sha = "sha256:";
    static string Id(char c) => new(c, 64);
    static string Hash(string of) => Sha + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(of)));

    static ContainerSummary Box(string id, string name, string image, string state, Dictionary<string, string>? labels = null, params (int Private, int Public)[] ports) => new()
    {
        Id = id,
        Names = ["/" + name],
        Image = image,
        ImageID = Hash(image),
        State = state,
        Status = state == "running" ? "Up 3 hours" : "Exited (0) 2 hours ago",
        Labels = labels ?? [],
        Ports = ports.Select(p => new PortMapping { IP = "127.0.0.1", PrivatePort = p.Private, PublicPort = p.Public, Type = "tcp" }).ToList(),
    };

    static ContainerSummary Mount(ContainerSummary container, string volume, string at)
    {
        container.Mounts = [new() { Type = "volume", Name = volume, Source = $"/var/lib/docker/volumes/{volume}/_data", Destination = at, RW = true }];
        return container;
    }

    static Dictionary<string, string> Compose(string project, string service) =>
        new() { [ContainerItem.ProjectLabel] = project, [ContainerItem.ServiceLabel] = service, ["com.docker.compose.project.working_dir"] = OnWindows ? $@"C:\Users\me\src\{project}" : $"/Users/me/src/{project}" };

    static Dictionary<string, string> Kind(string cluster, string role) => new() { [KindClusters.ClusterLabel] = cluster, [KindClusters.RoleLabel] = role };

    static List<ContainerSummary> Containers =>
    [
        Mount(Box(Id('1'), "contoso-db-1", "postgres:17-alpine", "running", Compose("contoso", "db"), (5432, 5433)), "contoso_pgdata", "/var/lib/postgresql/data"),
        Box(Id('2'), "contoso-web-1", "contoso/web:2.4", "running", Compose("contoso", "web"), (8080, 8080)),
        Box(Id('3'), "contoso-worker-1", "contoso/worker:2.4", "exited", Compose("contoso", "worker")),
        Box(Id('4'), "dev-control-plane", "kindest/node:v1.34.0", "running", Kind("dev", "control-plane"), (6443, 6443)),
        Box(Id('5'), "dev-worker", "kindest/node:v1.34.0", "running", Kind("dev", "worker")),
        Box(Id('6'), "elated_hopper", "alpine:3.22", "exited"),
        Box(Id('7'), "redis", "redis:7", "running", null, (6379, 6379)),
        Box(Id('8'), "northwind-reporting", "ghcr.io/northwind/reporting:1.8.2", "running", null, (3000, 3000)),
    ];

    static readonly List<ImageSummary> Images =
    [
        new() { Id = Hash("contoso/web:2.4"), RepoTags = ["contoso/web:2.4"], Size = 116_000_000, Created = When.ToUnixTimeSeconds() },
        new() { Id = Hash("contoso/worker:2.4"), RepoTags = ["contoso/worker:2.4"], Size = 98_400_000, Created = When.AddDays(-1).ToUnixTimeSeconds() },
        new() { Id = Hash("postgres:17-alpine"), RepoTags = ["postgres:17-alpine"], Size = 278_000_000, Created = When.AddDays(-12).ToUnixTimeSeconds() },
        new() { Id = Hash("kindest/node:v1.34.0"), RepoTags = ["kindest/node:v1.34.0"], Size = 1_020_000_000, Created = When.AddDays(-40).ToUnixTimeSeconds() },
        new() { Id = Hash("redis:7"), RepoTags = ["redis:7"], Size = 137_000_000, Created = When.AddDays(-20).ToUnixTimeSeconds() },
        new() { Id = Hash("<none>:<none>"), RepoTags = ["<none>:<none>"], Size = 74_500_000, Created = When.AddDays(-9).ToUnixTimeSeconds() },
    ];

    static readonly List<Volume> Volumes =
    [
        new() { Name = "contoso_pgdata", Driver = "local", Mountpoint = "/var/lib/docker/volumes/contoso_pgdata/_data", CreatedAt = "2026-11-01T09:30:00Z", Labels = Compose("contoso", "db"), UsageData = new() { Size = 412_000_000, RefCount = 1 } },
        new() { Name = "fabrikam-uploads", Driver = "local", Mountpoint = "/var/lib/docker/volumes/fabrikam-uploads/_data", CreatedAt = "2026-10-20T14:00:00Z", UsageData = new() { Size = 1_800_000_000, RefCount = 0 } },
        new() { Name = Hash("anonymous")[Sha.Length..], Driver = "local", Mountpoint = "/var/lib/docker/volumes/x/_data", CreatedAt = "2026-09-02T08:00:00Z", UsageData = new() { Size = 12_000, RefCount = 0 } },
    ];

    static readonly List<NetworkSummary> Networks =
    [
        new() { Id = Id('n'), Name = "bridge", Driver = "bridge", Scope = "local", IPAM = new() { Config = [new() { Subnet = "172.17.0.0/16", Gateway = "172.17.0.1" }] } },
        new() { Id = Id('m'), Name = "contoso_default", Driver = "bridge", Scope = "local", Labels = Compose("contoso", ""), IPAM = new() { Config = [new() { Subnet = "172.19.0.0/16", Gateway = "172.19.0.1" }] },
            Containers = new() { [Id('1')] = new() { Name = "contoso-db-1", IPv4Address = "172.19.0.2/16" }, [Id('2')] = new() { Name = "contoso-web-1", IPv4Address = "172.19.0.3/16" } } },
        new() { Id = Id('k'), Name = "kind", Driver = "bridge", Scope = "local", IPAM = new() { Config = [new() { Subnet = "172.18.0.0/16", Gateway = "172.18.0.1" }] },
            Containers = new() { [Id('4')] = new() { Name = "dev-control-plane", IPv4Address = "172.18.0.2/16" }, [Id('5')] = new() { Name = "dev-worker", IPv4Address = "172.18.0.3/16" } } },
        new() { Id = Id('h'), Name = "host", Driver = "host", Scope = "local" },
        new() { Id = Id('o'), Name = "none", Driver = "null", Scope = "local" },
    ];

    static FixtureEngine Engine()
    {
        var df = new SystemDf
        {
            Images = Images,
            Containers = Containers.Select(c => new DfContainer { Id = c.Id, Names = c.Names, Image = c.Image, State = c.State, SizeRw = 48_000_000 }).ToList(),
            Volumes = Volumes,
            BuildCache = [new() { ID = "a", Size = 2_300_000_000, InUse = false }, new() { ID = "b", Size = 310_000_000, InUse = true }],
        };
        var engine = new FixtureEngine()
            .Answer("containers/json", JsonSerializer.Serialize(Containers, ContainerJson.Default.ListContainerSummary))
            .Answer("images/json", JsonSerializer.Serialize(Images, ImageJson.Default.ListImageSummary))
            .Answer("volumes", JsonSerializer.Serialize(new VolumeList { Volumes = Volumes }, VolumeJson.Default.VolumeList))
            .Answer("networks", JsonSerializer.Serialize(Networks, NetworkJson.Default.ListNetworkSummary))
            .Answer("system/df", JsonSerializer.Serialize(df, SystemJson.Default.SystemDf));
        foreach (var n in Networks) engine.Answer("networks/" + n.Id, JsonSerializer.Serialize(n, NetworkJson.Default.NetworkSummary));
        return engine;
    }

    static readonly IReadOnlyList<ClusterVolume> ClusterVolumesFixture =
    [
        new("pvc-3b9e41d2-7c0a-4f43-9a51-0f2e8c6d1a77", "contoso", "pgdata", "nfs", "10Gi", ["ReadWriteOnce"], "Bound", VolumeProvider.Nfs,
            "dockyard-nfs:/contoso/pgdata", "/var/lib/docker/volumes/dockyard-nfs/_data/contoso/pgdata"),
        new("pvc-81f0c5aa-2d6e-4b1f-8e3c-5a9d7b2e4c10", "contoso", "uploads", "nfs", "2Gi", ["ReadWriteMany"], "Bound", VolumeProvider.Nfs,
            "dockyard-nfs:/contoso/uploads", "/var/lib/docker/volumes/dockyard-nfs/_data/contoso/uploads"),
        new("pvc-c47d2e19-90b3-4a6f-b8d5-3e1f6a0c9b82", "monitoring", "victoria-metrics", "standard", "8Gi", ["ReadWriteOnce"], "Released", VolumeProvider.NodeLocal,
            "/var/local-path-provisioner/pvc-c47d2e19-90b3-4a6f-b8d5-3e1f6a0c9b82_monitoring_victoria-metrics on node dev-worker", null),
        new(null, "fabrikam", "reports", "nfs", "1Gi", ["ReadWriteMany"], "Pending", VolumeProvider.Other, "Not provisioned yet", null),
    ];

    static readonly List<BuildRecord> Builds =
    [
        new("q1w2e3", "contoso/web:2.4", When.AddMinutes(-12), When.AddMinutes(-11), "Completed", 14, 14, 9),
        new("r4t5y6", "contoso/worker:2.4", When.AddMinutes(-40), When.AddMinutes(-38), "Completed", 11, 11, 2),
        new("u7i8o9", "fabrikam/api:dev", When.AddHours(-3), When.AddHours(-3).AddSeconds(52), "Error", 9, 6, 4),
        new("p0a1s2", "northwind/db-tools:latest", When.AddDays(-1), When.AddDays(-1).AddMinutes(4), "Completed", 7, 7, 0),
    ];

    public static readonly ClusterDefinition DevDefinition = new(KindCli.Config(1), ClusterStorage.Nfs, ["metrics-server", "traefik", "headlamp"]);

    public static readonly string[] SectionNames =
    [
        "containers", "containers-cluster", "containers-cluster-create", "containers-cluster-addons", "containers-cluster-logs", "containers-cluster-storage", "containers-compose-logs", "containers-no-kind", "containers-logs", "containers-sorted", "images", "images-sorted", "images-scan", "volumes", "networks", "builds", "disk",
    ];

    public static void RenderSections(string screen, string folder)
    {
        var app = Application.Current!;
        try
        {
            foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
                foreach (var size in Sizes)
                {
                    app.RequestedThemeVariant = theme;
                    RenderSection(screen, $"{screen}-{theme.Key.ToString()!.ToLowerInvariant()}-{size.Name}", size.Width, size.Height, folder);
                }
        }
        finally { app.RequestedThemeVariant = ThemeVariant.Default; }
    }

    // Runs the dispatcher until the task is done: the engine's answers come back as dispatcher jobs.
    static void Wait(Task task)
    {
        var until = DateTime.UtcNow.AddSeconds(20);
        while (!task.IsCompleted && DateTime.UtcNow < until)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }
        if (!task.IsCompleted) throw new TimeoutException("A section did not finish loading from the fixtures");
    }

    // Two containers' logs side by side, one writing every 100 ms and the other every 1.3 s, locked by time.
    // Rows as the log shows them with timestamps on, without changing the setting other tests read.
    static void Lines(LogsViewModel logs, string text)
    {
        for (var i = 0; i < 30; i++)
        {
            var at = When.AddSeconds(i * 2.5);
            logs.Rows.Add(new LogRow(AnsiLine.From($"{at.ToLocalTime():HH:mm:ss.fff}  {text} #{i}"), false, at));
        }
    }

    static void SideBySideLogs(ShellViewModel shell)
    {
        string[] paths = ["/api/orders", "/api/menu", "/health", "/api/orders/{0}", "/api/basket", "/api/orders/{0}/status"];
        string Web(int i) => $"info: GET {string.Format(CultureInfo.InvariantCulture, paths[i * 7 % paths.Length], 4100 + i / 10)} {(i % 23 == 0 ? 404 : 200)} in {2 + i * 37 % 41 / 10.0:0.0} ms";
        string Worker(int i) => i % 9 == 4
            ? $"warn: order {4100 + i} waits for stock of 'Ethiopia Yirgacheffe', retry in 30 s"
            : $"info: order {4100 + i} sent to the roastery ({1 + i % 4} items) in {120 + i * 53 % 160} ms";
        foreach (var (name, interval, count, line) in new (string, double, int, Func<int, string>)[] { ("contoso-web-1", 0.1, 400, Web), ("contoso-worker-1", 1.3, 40, Worker) })
        {
            var logs = new LogsViewModel();
            for (var i = 0; i < count; i++)
                logs.Rows.Add(new LogRow(AnsiLine.From(line(i)), false, When.AddSeconds(i * interval)));
            shell.Logs.Tabs.Add(new LogTab(name, name, logs, null));
        }
        shell.Logs.Tabs[0].IsShown = false;
        shell.Logs.SideBySide = true;
        shell.Notices.Activity.IsOpen = true;
    }

    static void RenderSection(string screen, string file, double width, double height, string folder)
    {
        var shell = TestShell.New(new FakeSetup(installed: true, windows: OnWindows), host: Os);
        var engine = shell.Session;
        Set(engine, "client", new DockerClient(DockerEndpoint.Parse(OnWindows ? "npipe:////./pipe/dockyard_linux" : "unix:///nonexistent.sock"), Engine()));
        // The field, not the property: Builds answers a context change by asking this machine's docker for its history.
        Set(engine, "contextName", OnWindows ? "linux" : "dockyard");
        Set(engine, "State", SessionState.Connected);
        engine.Containers.Reset(Containers);
        var usage = new Dictionary<string, (double, ulong)> { [Id('1')] = (6.8, 90_400_000), [Id('2')] = (1.5, 93_400_000), [Id('4')] = (3.2, 105_200_000), [Id('5')] = (2.2, 84_500_000), [Id('7')] = (5.8, 69_700_000), [Id('8')] = (1.5, 229_400_000) };
        foreach (var (id, (cpu, memory)) in usage) engine.Containers.Get(id)!.ApplyUsage(new ContainerUsage(cpu, memory, 8_000_000_000));

        // What this machine has installed must not show: every docker tool is there, and kind is unless the screen says not.
        Wait(shell.Tools.Refresh());

        var kind = screen.Split('-')[0];
        // Without OnShown, which for Builds would ask this machine's docker for its build history.
        Set(shell, "currentSection", shell.Sections.Append(shell.Settings).First(s => s.Title.Equals(kind, StringComparison.OrdinalIgnoreCase)));
        Raise(shell, nameof(ShellViewModel.CurrentSection));
        foreach (var section in shell.Sections.Select(s => s.Content).OfType<SectionViewModel>().Where(s => s is not BuildsViewModel))
            Wait(section.Reload());
        Wait(shell.Clusters.Reload());
        Set(shell.Clusters, "kind", screen == "containers-no-kind" ? null : ToolPath("kind"));
        Raise(shell.Clusters, nameof(ClustersViewModel.HasKind), nameof(ClustersViewModel.MissingKind), nameof(ClustersViewModel.Hint), nameof(ClustersViewModel.HasHint), nameof(ClustersViewModel.HintLink));
        Call(shell.Clusters, "RefreshCommands");

        switch (kind)
        {
            case "containers" when screen == "containers-cluster":
                shell.Containers.SelectedRow = shell.Containers.Store.Rows.OfType<ClusterRow>().First();
                break;
            case "containers" when screen == "containers-cluster-create":
                shell.Clusters.LocateHelm = () => ToolPath("helm");
                shell.Clusters.CreateCommand.Execute(null);
                break;
            case "containers" when screen == "containers-cluster-addons":
                shell.Containers.SelectedRow = shell.Containers.Store.Rows.OfType<ClusterRow>().First();
                shell.Clusters.OpenAddons(shell.Clusters.Rows.First(r => r.Name == "dev"), DevDefinition, ToolPath("helm"));
                break;
            case "containers" when screen == "containers-logs":
                SideBySideLogs(shell);
                break;
            case "containers" when screen == "containers-cluster-logs":
                shell.Containers.SelectedRow = shell.Containers.Store.Rows.OfType<ClusterRow>().First();
                var cluster = (ClusterDetail)shell.Containers.Detail!;
                cluster.SelectedTab = ClusterDetail.LogsTab;
                Lines(cluster.Logs, "dev-control-plane | I1130 kubelet started");
                break;
            case "containers" when screen == "containers-cluster-storage":
                shell.Containers.SelectedRow = shell.Containers.Store.Rows.OfType<ClusterRow>().First();
                var stored = (ClusterDetail)shell.Containers.Detail!;
                stored.ReadVolumes = () => Task.FromResult(ClusterVolumesFixture);
                stored.SelectedTab = ClusterDetail.StorageTab;
                break;
            case "containers" when screen == "containers-compose-logs":
                shell.Containers.SelectedRow = shell.Containers.Store.Rows.OfType<ProjectRow>().First();
                var compose = (ComposeDetailViewModel)shell.Containers.Detail!;
                compose.SelectedTab = 2;
                Lines(compose.Logs, "web-1 | GET /health 200");
                break;
            case "containers" when screen == "containers-sorted":
                shell.Containers.Sort.Toggle(ContainerColumn.State);
                // A project first: its detail reads nothing from the fixtures, where a container's would ask to inspect it.
                shell.Containers.SelectedItems.Add(shell.Containers.Store.FindProject("contoso")!);
                shell.Containers.SelectedItems.Add(shell.Containers.Store.Rows.OfType<ContainerItem>().First(c => c.Name == "elated_hopper"));
                break;
            case "images" when screen == "images-scan":
                var scanned = (ImagesViewModel)shell.CurrentSection.Content;
                scanned.Scans = new ImageScans(Directory.CreateTempSubdirectory("dockyard-screens-scans-").FullName);
                scanned.Docker = args => Task.FromResult(args.Contains("volume") ? (0, "[]", "") : args[^1] == "update" ? (0, "", "") : (0, ScanJson, ""));
                scanned.Selected = scanned.Rows.First(r => r.Reference == "contoso/web:2.4");
                scanned.ScanCommand.Execute(null);
                break;
            case "images" when screen == "images-sorted":
                var bySize = (ImagesViewModel)shell.CurrentSection.Content;
                bySize.Sort.Toggle(ImageColumn.Size);
                bySize.Selected = bySize.Rows.First(r => r.Reference == "postgres:17-alpine");
                break;
            case "images":
                var images = (ImagesViewModel)shell.CurrentSection.Content;
                images.Selected = images.Rows.First(r => r.Reference == "contoso/web:2.4");
                break;
            case "volumes":
                var volumes = (VolumesViewModel)shell.CurrentSection.Content;
                volumes.Selected = volumes.Rows.First(r => r.Name == "contoso_pgdata");
                break;
            case "networks":
                var networks = (NetworksViewModel)shell.CurrentSection.Content;
                networks.Selected = networks.Rows.First(r => r.Name == "contoso_default");
                break;
            case "builds":
                var builds = (BuildsViewModel)shell.CurrentSection.Content;
                Set(builds, "all", Builds);
                Call(builds, "ApplyFilter");
                break;
        }

        var window = new MainWindow(WindowChrome.For(Os)) { DataContext = shell, Width = width, Height = height };
        Show(window);
        for (var i = 0; i < 4; i++)
        {
            Thread.Sleep(40);
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();
        }
        window.CaptureRenderedFrame()?.Save(Path.Combine(folder, file + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        window.Close();
        shell.Containers.Shutdown();
        // The order is remembered in the settings every screen shares, so a sorted screen puts the lists' own back.
        if (shell.Containers.Sort.Column != ContainerColumn.Type || shell.Containers.Sort.Descending)
        {
            shell.Containers.Sort.Toggle(ContainerColumn.Type);
            if (shell.Containers.Sort.Descending) shell.Containers.Sort.Toggle(ContainerColumn.Type);
        }
        if (shell.Sections.Select(s => s.Content).OfType<ImagesViewModel>().Single().Sort is { } imageSort && (imageSort.Column != ImageColumn.Name || imageSort.Descending))
        {
            imageSort.Toggle(ImageColumn.Name);
            if (imageSort.Descending) imageSort.Toggle(ImageColumn.Name);
        }
    }

    static void Raise(object target, params string[] names) =>
        typeof(Observable).GetMethod("Raise", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, [names]);
}
