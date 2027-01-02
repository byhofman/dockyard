using Avalonia.Threading;
using Dockyard.Hosts;
using Dockyard.Setup;
using LockingProcess = Dockyard.Core.LockingProcess;

namespace Dockyard.Dashboard.Features.Setup;

// The real facade, one for the whole dashboard. Its checks start processes and read files before their first await, so
// they run on the thread pool, never on the UI thread.
sealed class DockyardSetupSource(DockyardSetup setup) : ISetupSource
{
    public bool IsInstalled => setup.IsInstalled;
    public string SelfId => setup.SelfId;
    public IReadOnlyList<SettingDefinition> SettingDefinitions => setup.SettingDefinitions;

    public IReadOnlyList<ComponentRow> Components() => setup.Components();
    public Task<IReadOnlyList<ComponentRow>> ComponentsAsync(CancellationToken ct) => Task.Run(() => setup.ComponentsAsync(ct), ct);
    public string GetSetting(string key) => setup.GetSetting(key);
    public HandedOverResult? TakeHandedOver() => setup.TakeHandedOver();
    public Task SetSetting(string key, string value, IProgress<SetupProgress> progress) => Task.Run(() => setup.SetSetting(key, value, Ui(progress)));
    public Task<int> Setup(SetupRequest request, IProgress<SetupProgress> progress, CancellationToken ct) => Task.Run(() => setup.Setup(request, Ui(progress), ct), ct);
    public Task Add(string id, IProgress<SetupProgress> progress) => Task.Run(() => setup.Add(id, Ui(progress)));
    public Task Remove(string id, bool removeData, IProgress<SetupProgress> progress) => Task.Run(() => setup.Remove(id, removeData, Ui(progress)));
    public Task Update(IReadOnlyList<string>? ids, IProgress<SetupProgress> progress) => Task.Run(() => setup.Update(ids, Ui(progress)));
    public Task<IReadOnlyList<LockingProcess>> LockingProcesses(IReadOnlyList<string>? ids) => Task.Run(() => setup.LockingProcesses(ids));
    public Task StopProcesses(IReadOnlyList<LockingProcess> processes) => setup.StopProcesses(processes);
    public Task SetTargetVersion(string id, string? version) => Task.Run(() => setup.SetTargetVersion(id, version));
    public Task<IReadOnlyList<string>> VersionWarnings(string id, string version) => Task.Run(() => setup.VersionWarnings(id, version));
    public Task<RollBackPlan> PlanRollBack(string id) => Task.Run(() => setup.PlanRollBack(id));
    public Task RollBack(RollBackPlan plan, IProgress<SetupProgress> progress) => Task.Run(() => setup.RollBack(plan, Ui(progress)));
    public Task Uninstall(bool removeData, IReadOnlyCollection<string> keep, IProgress<SetupProgress> progress) => Task.Run(() => setup.Uninstall(removeData, Ui(progress), keep: keep));
    public IReadOnlyList<string> KeepableOnUninstall => setup.KeepableOnUninstall;
    public Task Import(IProgress<SetupProgress> progress) => Task.Run(() => setup.Import(Ui(progress)));
    public Task StartEngine(EngineId engine) => Task.Run(() => setup.StartEngine(engine));
    public Task StopEngine(EngineId engine) => Task.Run(() => setup.StopEngine(engine));
    public IReadOnlyList<EngineId> InstalledEngines() => setup.InstalledEngines().Select(e => e.Engine).ToList();
    public Task<EngineStatus> EngineStatus(EngineId engine) => Task.Run(() => setup.Status(engine));
    public IReadOnlyList<EngineLogFile> EngineLogFiles() => DockyardSetup.EngineLogFiles();
    public Task UseEngine(EngineId engine) => Task.Run(() => setup.UseEngine(engine));
    public Task<string> ClusterCa(string cluster) => Task.Run(() => setup.ClusterCa(cluster));
    public Task PushClusterWants() => Task.Run(() => setup.PushClusterWants());
    public IReadOnlyList<string> ListDomains() => setup.ListDomains();
    public string? DomainProblem(string domain) => setup.DomainProblem(domain);
    public Task<PublicDomainCheck> CheckPublic(string domain) => Task.Run(() => setup.CheckPublic(domain));
    public Task DeclareDomain(string domain, IProgress<SetupProgress> progress) => Task.Run(() => setup.DeclareDomain(domain, Ui(progress)));
    public Task RemoveDomain(string domain, IProgress<SetupProgress> progress) => Task.Run(() => setup.RemoveDomain(domain, Ui(progress)));
    public Task<IReadOnlyList<Kind.DomainIssuer>> DomainIssuers(string cluster) => Task.Run(() => setup.DomainIssuers(cluster));

    static IProgress<SetupProgress> Ui(IProgress<SetupProgress> progress) => new OnUiThread(progress);

    sealed class OnUiThread(IProgress<SetupProgress> inner) : IProgress<SetupProgress>
    {
        public void Report(SetupProgress value)
        {
            if (Dispatcher.UIThread.CheckAccess()) inner.Report(value);
            else Dispatcher.UIThread.Post(() => inner.Report(value));
        }
    }
}
