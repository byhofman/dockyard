using Dockyard.Setup;

namespace Dockyard.Dashboard;

sealed class HeadlessSetup(DockyardSetup setup) : IHeadlessSetup
{
    public Task<int> Setup(SetupRequest request, IProgress<SetupProgress> progress, CancellationToken ct) => setup.Setup(request, progress, ct);
    public Task Update(IReadOnlyList<string>? ids, IProgress<SetupProgress> progress) => setup.Update(ids, progress);
    public Task Add(string id, IProgress<SetupProgress> progress) => setup.Add(id, progress);
    public Task Remove(string id, bool removeData, IProgress<SetupProgress> progress) => setup.Remove(id, removeData, progress);
    public Task Uninstall(bool removeData, IProgress<SetupProgress> progress, bool silent, IReadOnlyCollection<string> keep) => setup.Uninstall(removeData, progress, silent, keep);
    public void Dispose() => setup.Dispose();
}
