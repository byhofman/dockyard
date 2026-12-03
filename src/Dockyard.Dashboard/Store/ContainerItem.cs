using System.Globalization;
using System.Text.RegularExpressions;
using Dockyard.Dashboard.Common;
using Dockyard.Engine;

namespace Dockyard.Dashboard.Store;

sealed partial class ContainerItem(string id) : Observable
{
    public const string ProjectLabel = "com.docker.compose.project";
    public const string ServiceLabel = "com.docker.compose.service";
    // Samples kept per chart: docker sends one a second, so this is how many seconds the sparklines show.
    public const int HistoryLength = 60;
    public static string HistoryText => $"Last {HistoryLength} seconds. Stats are only collected while this window is open.";

    string name = "", image = "", state = "", status = "", project = "", service = "";
    IReadOnlyList<PublishedPort> ports = [];
    double cpu;
    ulong memory, memoryLimit;
    bool hasUsage;
    double[] cpuHistory = [], memoryHistory = [];

    public string Id { get; } = id;
    public string ImageId { get; private set; } = "";
    public IReadOnlyDictionary<string, string> Labels { get; private set; } = new Dictionary<string, string>();
    public IReadOnlyList<string> VolumeNames { get; private set; } = [];
    public IReadOnlyList<string> BindTargets { get; private set; } = [];
    public IReadOnlyDictionary<string, string> Addresses { get; private set; } = new Dictionary<string, string>();
    public string ShortId => Id[..Math.Min(12, Id.Length)];
    public string Name { get => name; private set => Set(ref name, value); }
    public override string ToString() => Name;
    public string Image { get => image; private set => Set(ref image, value); }
    public string Status
    {
        get => status;
        private set { if (Set(ref status, value)) Raise(nameof(ExitCode), nameof(Failed), nameof(StateText), nameof(StateName)); }
    }
    public string Project { get => project; private set => Set(ref project, value); }
    public string Service { get => service; private set => Set(ref service, value); }
    public IReadOnlyList<PublishedPort> Ports { get => ports; private set => Set(ref ports, value); }
    public bool InProject => Project.Length > 0;
    // Shown under a row of its own: a compose project, or a kind cluster with its load balancer proxies.
    public bool IsGrouped => InProject || IsSystem || Labels.ContainsKey(KindLabels.Cluster) || Labels.ContainsKey(KindLabels.LoadBalancerCluster) || Labels.ContainsKey(KindLabels.ForwarderCluster);

    // A service Dockyard runs for itself, such as kind's cloud provider or the NFS server: shown, not managed here.
    public bool IsSystem => ContainerLabels.IsService(Labels);
    public bool IsManaged => !IsSystem;
    public string PortsText => string.Join("  ", Ports.Select(p => p.Text));

    public string State
    {
        get => state;
        private set
        {
            if (Set(ref state, value))
                Raise(nameof(IsRunning), nameof(IsStopped), nameof(ToggleText), nameof(TerminalTip), nameof(ExitCode), nameof(Failed), nameof(StateText), nameof(StateName));
        }
    }

    public bool IsRunning => State is "running" or "restarting" or "paused";
    public bool IsStopped => !IsRunning;
    public string ToggleText => IsRunning ? "Stop" : "Start";
    public string TerminalTip => IsRunning ? "Open a shell in your terminal (E)" : "Start the container to open a terminal in it";

    // The code it exited with, as docker puts it in the status: "Exited (1) 3 minutes ago".
    public int? ExitCode => !IsRunning && ExitedStatus().Match(Status) is { Success: true } m
        && int.TryParse(m.Groups["code"].Value, CultureInfo.InvariantCulture, out var code) ? code : null;

    // Ended by an error rather than stopped. docker stop ends a container with SIGTERM (143), or SIGKILL (137) when it
    // does not stop in time, and Ctrl+C with SIGINT (130): those are stops someone asked for.
    public bool Failed => ExitCode is { } code && code is not (0 or 130 or 137 or 143);

    // What a stopped row says where a running one shows its CPU and memory.
    public string StateText
    {
        get
        {
            if (IsRunning) return "";
            if (State == "created") return "Never started";
            if (ExitedStatus().Match(Status) is not { Success: true } m) return Status;
            var when = m.Groups["when"].Value.Trim();
            var what = Failed ? $"Failed (code {ExitCode})" : "Stopped";
            return when.Length > 0 ? $"{what} {when}" : what;
        }
    }

    // The state in words, for the dot in front of the row.
    public string StateName => State switch
    {
        "running" => "Running",
        "paused" => "Paused",
        "restarting" => "Restarting",
        "created" => "Never started",
        _ when Failed => $"Failed with exit code {ExitCode}",
        _ => "Stopped",
    };

    [GeneratedRegex(@"^Exited \((?<code>-?\d+)\)(?<when>.*)$")]
    private static partial Regex ExitedStatus();

    public bool HasUsage { get => hasUsage; private set => Set(ref hasUsage, value); }
    public double CpuPercent { get => cpu; private set => Set(ref cpu, value); }
    public ulong MemoryBytes { get => memory; private set => Set(ref memory, value); }
    public string UsageText => HasUsage ? $"{CpuPercent:0.0}%  {Format.Bytes(MemoryBytes)}" : "";
    public string MemoryText => HasUsage ? Format.Bytes(MemoryBytes) : "";

    // The top of each chart: CPU against one core, or more when it uses more, and memory against the container's limit
    // when the engine has one.
    public double CpuScale => Math.Max(100, Math.Ceiling(CpuHistory.DefaultIfEmpty(0).Max() / 100) * 100);
    public double MemoryScale => memoryLimit > 0 ? memoryLimit : Math.Max(1, MemoryHistory.DefaultIfEmpty(0).Max() * 1.25);
    public string CpuScaleText => $"of {CpuScale:0} %";
    public string MemoryScaleText => memoryLimit > 0 ? $"of {Format.Bytes(memoryLimit)}" : $"chart top {Format.Bytes(MemoryScale)}";
    public double[] CpuHistory { get => cpuHistory; private set => Set(ref cpuHistory, value); }
    public double[] MemoryHistory { get => memoryHistory; private set => Set(ref memoryHistory, value); }

    public void Update(ContainerSummary s)
    {
        Name = s.Name;
        ImageId = s.ImageID;
        Labels = s.Labels ?? [];
        VolumeNames = (s.Mounts ?? []).Where(m => m.Type == "volume" && m.Name is not null).Select(m => m.Name!).ToList();
        BindTargets = (s.Mounts ?? []).Where(m => m.Type == "bind").Select(m => m.Destination).ToList();
        Addresses = (s.NetworkSettings?.Networks ?? []).Where(n => n.Value.IPAddress.Length > 0).ToDictionary(n => n.Key, n => n.Value.IPAddress);
        Image = s.Image;
        State = s.State;
        Status = s.Status;
        Project = s.Labels?.GetValueOrDefault(ProjectLabel) ?? "";
        Raise(nameof(InProject), nameof(IsGrouped), nameof(IsSystem), nameof(IsManaged));
        Service = s.Labels?.GetValueOrDefault(ServiceLabel) ?? "";
        var newPorts = PortsOf(s);
        if (!newPorts.SequenceEqual(Ports))
        {
            Ports = newPorts;
            Raise(nameof(PortsText));
        }
        if (!IsRunning) ClearUsage();
    }

    public void ApplyUsage(ContainerUsage usage)
    {
        CpuPercent = usage.CpuPercent;
        MemoryBytes = usage.MemoryBytes;
        memoryLimit = usage.MemoryLimitBytes;
        HasUsage = true;
        CpuHistory = Append(CpuHistory, usage.CpuPercent);
        MemoryHistory = Append(MemoryHistory, usage.MemoryBytes);
        Raise(nameof(UsageText), nameof(MemoryText), nameof(CpuScale), nameof(MemoryScale), nameof(CpuScaleText), nameof(MemoryScaleText));
    }

    public void ClearUsage()
    {
        if (!HasUsage) return;
        HasUsage = false;
        CpuHistory = [];
        MemoryHistory = [];
        Raise(nameof(UsageText), nameof(MemoryText));
    }

    static double[] Append(double[] history, double value)
    {
        var keep = Math.Min(history.Length, HistoryLength - 1);
        var next = new double[keep + 1];
        Array.Copy(history, history.Length - keep, next, 0, keep);
        next[keep] = value;
        return next;
    }

    internal static List<PublishedPort> PortsOf(ContainerSummary s) => s.Ports
        .Where(p => p.PublicPort is > 0)
        .Select(p => new PublishedPort(p.PublicPort!.Value, p.PrivatePort, p.Type))
        .Distinct()
        .OrderBy(p => p.HostPort)
        .ToList();
}
