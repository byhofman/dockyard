using Dockyard.Dashboard.Features.Setup;
using Dockyard.Hosts;
using Dockyard.Setup;

namespace Dockyard.Dashboard.Tests;

// The facade as the screens see it, over the prototype's Mac rows: it writes down every call, reports the given lines,
// and holds each run open until Release.
sealed class RecordingSetup(bool installed = true) : ISetupSource
{
    TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly Dictionary<string, string> values = [];

    public List<string> Calls { get; } = [];
    public IReadOnlyList<SetupProgress> Lines { get; set; } = [];
    public bool Installed { get; set; } = installed;
    public string CaPem { get; set; } = "PEM";

    public bool IsInstalled => Installed;
    public string SelfId => "DockyardCli";
    public IReadOnlyList<SettingDefinition> SettingDefinitions => global::Dockyard.Setup.SettingDefinitions.All;
    public IReadOnlyList<ComponentRow>? Rows { get; set; }
    public IReadOnlyList<ComponentRow> Components() => Rows ?? Fictive.MacRows(Installed);
    public int ComponentLoads { get; private set; }
    public HandedOverResult? HandedOver { get; set; }
    public HandedOverResult? TakeHandedOver() { var result = HandedOver; HandedOver = null; return result; }
    // When set, a load reads the rows at once and returns them once it is released, as a slow check does.
    public TaskCompletionSource? LoadHold { get; set; }
    public async Task<IReadOnlyList<ComponentRow>> ComponentsAsync(CancellationToken ct)
    {
        ComponentLoads++;
        var rows = Components();
        if (LoadHold is { } hold) await hold.Task;
        return rows;
    }

    public string GetSetting(string key) => values.TryGetValue(key, out var v) ? v
        : SettingDefinitions.First(d => d.Key == key) switch
        {
            { Kind: SettingKind.Choice or SettingKind.Many, Choices: [var first, ..] } => first,
            { Kind: SettingKind.EngineFile } => "{}",
            _ => global::Dockyard.Setup.SettingDefinitions.Off,
        };

    public void Set(string key, string value) => values[key] = value;

    public void Release()
    {
        var done = hold;
        hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        done.TrySetResult();
    }

    // Ends the run that waits with this error, as a failed update or a move that did not happen.
    public void Fail(string message)
    {
        var done = hold;
        hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        done.TrySetException(new InvalidOperationException(message));
    }

    async Task Run(string call, IProgress<SetupProgress> progress)
    {
        Calls.Add(call);
        foreach (var line in Lines) progress.Report(line);
        await hold.Task;
    }

    public Task SetSetting(string key, string value, IProgress<SetupProgress> progress) { values[key] = value; return Run($"set {key} {value}", progress); }
    public async Task<int> Setup(SetupRequest request, IProgress<SetupProgress> progress, CancellationToken ct)
    {
        await Run("setup " + string.Join(",", request.With), progress);
        Installed = true;
        return DockyardSetup.Ok;
    }
    public Task Add(string id, IProgress<SetupProgress> progress) => Run("add " + id, progress);
    public Task Remove(string id, bool removeData, IProgress<SetupProgress> progress) => Run("remove " + id, progress);
    // When set, the check for programs that use the files waits for it.
    public TaskCompletionSource<IReadOnlyList<Dockyard.Core.LockingProcess>>? LockHold { get; set; }
    public Task<IReadOnlyList<Dockyard.Core.LockingProcess>> LockingProcesses(IReadOnlyList<string>? ids) =>
        LockHold?.Task ?? Task.FromResult<IReadOnlyList<Dockyard.Core.LockingProcess>>([]);
    public Task Update(IReadOnlyList<string>? ids, IProgress<SetupProgress> progress) => Run("update " + string.Join(",", ids ?? []), progress);
    public Task SetTargetVersion(string id, string? version)
    {
        Calls.Add($"target {id} {version ?? "latest"}");
        return Task.CompletedTask;
    }
    public IReadOnlyList<string> Warnings { get; set; } = [];
    public Task<IReadOnlyList<string>> VersionWarnings(string id, string version) => Task.FromResult(Warnings);
    public RollBackPlan? Earlier { get; set; }
    public Task<RollBackPlan> PlanRollBack(string id) => Earlier is { } plan ? Task.FromResult(plan) : throw new InvalidOperationException("No earlier version is known");
    public Task RollBack(RollBackPlan plan, IProgress<SetupProgress> progress) => Run("rollback " + string.Join(",", plan.Moves.Select(m => $"{m.Id} {m.To}")), progress);
    public IReadOnlyList<string> KeepableOnUninstall { get; set; } = [];
    public Task Uninstall(bool removeData, IReadOnlyCollection<string> keep, IProgress<SetupProgress> progress) =>
        Run(keep.Count == 0 ? "uninstall" : $"uninstall keep={string.Join(',', keep)}", progress);
    public Task Import(IProgress<SetupProgress> progress) => Run("import", progress);

    // The engines installed here and what each reports; a start or a stop waits for EngineHold when one is set.
    public List<EngineId> Engines { get; set; } = [EngineId.Linux];
    public Dictionary<EngineId, EngineStatus> Statuses { get; } = [];
    public TaskCompletionSource? EngineHold { get; set; }
    public string? EngineFailure { get; set; }

    public IReadOnlyList<EngineLogFile> LogFiles { get; set; } = [];
    public IReadOnlyList<EngineLogFile> EngineLogFiles() => LogFiles;

    public IReadOnlyList<EngineId> InstalledEngines() => [.. Engines];
    public Task<EngineStatus> EngineStatus(EngineId engine) =>
        Task.FromResult(Statuses.GetValueOrDefault(engine) ?? new EngineStatus(false, null, null, null, null));

    public Task StartEngine(EngineId engine) => RunEngine("start", engine, new EngineStatus(true, "28.5.1", "linux/amd64", 0, 0));
    public Task StopEngine(EngineId engine) => RunEngine("stop", engine, new EngineStatus(false, null, null, null, null));

    async Task RunEngine(string what, EngineId engine, EngineStatus after)
    {
        Calls.Add($"{what} {EngineIds.Name(engine)}");
        if (EngineHold is { } hold) await hold.Task;
        if (EngineFailure is { } failure) throw new InvalidOperationException(failure);
        if (!(Statuses.GetValueOrDefault(engine)?.Running == true && after.Running)) Statuses[engine] = after;
    }
    public Task UseEngine(EngineId engine) { Calls.Add("use " + EngineIds.Name(engine)); return Task.CompletedTask; }
    public Task<string> ClusterCa(string cluster) { Calls.Add("ca " + cluster); return Task.FromResult(CaPem); }
    public Task PushClusterWants() { Calls.Add("wants"); return Task.CompletedTask; }

    public List<string> Domains { get; } = [];
    public PublicDomainCheck Public { get; set; } = new(false, null);
    public IReadOnlyList<string> ListDomains() => [.. Domains];
    public string? DomainProblem(string domain) => domain.Contains('.') ? null : "two labels or more";
    public Task<PublicDomainCheck> CheckPublic(string domain) { Calls.Add("check " + domain); return Task.FromResult(Public); }
    public Task DeclareDomain(string domain, IProgress<SetupProgress> progress) { Calls.Add("declare " + domain); Domains.Add(domain); return Task.CompletedTask; }
    public Task RemoveDomain(string domain, IProgress<SetupProgress> progress) { Calls.Add("remove-domain " + domain); Domains.Remove(domain); return Task.CompletedTask; }
}
