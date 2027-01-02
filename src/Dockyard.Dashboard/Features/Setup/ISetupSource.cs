using Dockyard.Dashboard.Sections;
using Dockyard.Hosts;
using Dockyard.Setup;
using LockingProcess = Dockyard.Core.LockingProcess;

namespace Dockyard.Dashboard.Features.Setup;

// The part of DockyardSetup the Setup, Tools and Settings screens use, with its own names and types, so the screens can
// be drawn over fictive rows and settings.
interface ISetupSource : IClusterSetup
{
    bool IsInstalled { get; }
    string SelfId { get; }
    IReadOnlyList<SettingDefinition> SettingDefinitions { get; }

    IReadOnlyList<ComponentRow> Components();
    Task<IReadOnlyList<ComponentRow>> ComponentsAsync(CancellationToken ct);
    string GetSetting(string key);
    Task SetSetting(string key, string value, IProgress<SetupProgress> progress);
    Task<int> Setup(SetupRequest request, IProgress<SetupProgress> progress, CancellationToken ct);
    Task Add(string id, IProgress<SetupProgress> progress);
    Task Remove(string id, bool removeData, IProgress<SetupProgress> progress);
    Task Update(IReadOnlyList<string>? ids, IProgress<SetupProgress> progress);
    // What would make an update of these fail by holding a tool's folder (null: every update), and the way to stop them.
    Task<IReadOnlyList<LockingProcess>> LockingProcesses(IReadOnlyList<string>? ids) => Task.FromResult<IReadOnlyList<LockingProcess>>([]);
    Task StopProcesses(IReadOnlyList<LockingProcess> processes) => Task.CompletedTask;
    // Holds a component at a version, or lets it follow the newest again with null.
    Task SetTargetVersion(string id, string? version) => throw new InvalidOperationException("There is no Dockyard setup here to do this with.");
    // The rules about versions that holding it there would break.
    Task<IReadOnlyList<string>> VersionWarnings(string id, string version) => Task.FromResult<IReadOnlyList<string>>([]);
    Task<RollBackPlan> PlanRollBack(string id) => throw new InvalidOperationException("There is no Dockyard setup here to do this with.");
    Task RollBack(RollBackPlan plan, IProgress<SetupProgress> progress) => throw new InvalidOperationException("There is no Dockyard setup here to do this with.");
    Task Uninstall(bool removeData, IReadOnlyCollection<string> keep, IProgress<SetupProgress> progress);
    // What can stay installed and working when Dockyard goes.
    IReadOnlyList<string> KeepableOnUninstall => [];
    HandedOverResult? TakeHandedOver() => null;
    Task Import(IProgress<SetupProgress> progress);
    Task StartEngine(EngineId engine);
    Task StopEngine(EngineId engine);
    // The engines this computer has; one that is not installed is left out.
    IReadOnlyList<EngineId> InstalledEngines();
    Task<EngineStatus> EngineStatus(EngineId engine);
    Task UseEngine(EngineId engine);
    IReadOnlyList<EngineLogFile> EngineLogFiles() => [];

    // Declared domains: none where there is no Dockyard setup to declare them with.
    IReadOnlyList<string> ListDomains() => [];
    string? DomainProblem(string domain) => null;
    Task<PublicDomainCheck> CheckPublic(string domain) => Task.FromResult(new PublicDomainCheck(false, null));
    Task DeclareDomain(string domain, IProgress<SetupProgress> progress) => throw new InvalidOperationException("There is no Dockyard setup here to do this with.");
    Task RemoveDomain(string domain, IProgress<SetupProgress> progress) => throw new InvalidOperationException("There is no Dockyard setup here to do this with.");
}
