using Dockyard.Setup;

namespace Dockyard.Dashboard;

// What the dashboard's command-line actions use of the facade.
interface IHeadlessSetup : IDisposable
{
    Task<int> Setup(SetupRequest request, IProgress<SetupProgress> progress, CancellationToken ct);
    Task Update(IReadOnlyList<string>? ids, IProgress<SetupProgress> progress);
    Task Add(string id, IProgress<SetupProgress> progress);
    Task Remove(string id, bool removeData, IProgress<SetupProgress> progress);
    Task Uninstall(bool removeData, IProgress<SetupProgress> progress, bool silent, IReadOnlyCollection<string> keep);
}
