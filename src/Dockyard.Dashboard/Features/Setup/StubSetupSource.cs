using Dockyard.Core;
using Dockyard.Hosts;
using Dockyard.Setup;

namespace Dockyard.Dashboard.Features.Setup;

// Stands in for DockyardSetup where there is none, as in the tests: installed, nothing listed, and every action refused.
sealed class StubSetupSource : ISetupSource
{
    const string NotYet = "There is no Dockyard setup here to do this with.";

    public bool IsInstalled => true;
    public string SelfId => ComponentIds.Name(Component.DockyardCli);
    public IReadOnlyList<SettingDefinition> SettingDefinitions => global::Dockyard.Setup.SettingDefinitions.All;

    public IReadOnlyList<ComponentRow> Components() => [];
    public Task<IReadOnlyList<ComponentRow>> ComponentsAsync(CancellationToken ct) => Task.FromResult(Components());
    public string GetSetting(string key) => SettingDefinitions.FirstOrDefault(d => d.Key == key) switch
    {
        { Kind: SettingKind.Choice or SettingKind.Many, Choices: [var first, ..] } => first,
        { Kind: SettingKind.EngineFile } => "{}",
        _ => global::Dockyard.Setup.SettingDefinitions.Off,
    };
    public Task SetSetting(string key, string value, IProgress<SetupProgress> progress) => throw new InvalidOperationException(NotYet);
    public Task<int> Setup(SetupRequest request, IProgress<SetupProgress> progress, CancellationToken ct) => throw new InvalidOperationException(NotYet);
    public Task Add(string id, IProgress<SetupProgress> progress) => throw new InvalidOperationException(NotYet);
    public Task Remove(string id, bool removeData, IProgress<SetupProgress> progress) => throw new InvalidOperationException(NotYet);
    public Task Update(IReadOnlyList<string>? ids, IProgress<SetupProgress> progress) => throw new InvalidOperationException(NotYet);
    public Task Uninstall(bool removeData, IReadOnlyCollection<string> keep, IProgress<SetupProgress> progress) => throw new InvalidOperationException(NotYet);
    public Task Import(IProgress<SetupProgress> progress) => throw new InvalidOperationException(NotYet);
    public Task StartEngine(EngineId engine) => throw new InvalidOperationException(NotYet);
    public Task StopEngine(EngineId engine) => throw new InvalidOperationException(NotYet);
    public IReadOnlyList<EngineId> InstalledEngines() => [];
    public Task<EngineStatus> EngineStatus(EngineId engine) => Task.FromResult(new EngineStatus(false, null, null, null, null));
    public Task UseEngine(EngineId engine) => throw new InvalidOperationException(NotYet);
    public Task<string> ClusterCa(string cluster) => throw new InvalidOperationException(NotYet);
    public Task PushClusterWants() => Task.CompletedTask;
}
