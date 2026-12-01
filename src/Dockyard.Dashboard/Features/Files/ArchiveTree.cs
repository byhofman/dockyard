using Dockyard.Engine;

namespace Dockyard.Dashboard.Features.Files;

// A whole tree read once from an archive, for every folder listed after it. The read belongs to the source, not to the
// listing that started it: clicking another folder cancels that listing, and the newer listing waits on the same read.
// Each listing stops waiting when its own token is cancelled; the read itself stops when the source is forgotten or
// disposed, and a read that failed is tried again by the next listing.
sealed class ArchiveTree(Func<IProgress<string>, CancellationToken, Task<FileTree>> read) : IDisposable
{
    readonly CancellationTokenSource lifetime = new();
    CancellationTokenSource? reading;
    Task<FileTree>? tree;
    IProgress<string>? status;

    public Task<FileTree> Get(IProgress<string> progress, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(lifetime.IsCancellationRequested, this);
        status = progress;
        if (tree is not { } current)
        {
            current = Start();
            // A read that failed at once is not kept: the next listing tries again.
            if (!current.IsCompleted || current.IsCompletedSuccessfully) tree = current;
        }
        return current.WaitAsync(ct);
    }

    async Task<FileTree> Start()
    {
        reading = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var mine = reading;
        try { return await read(new Progress<string>(s => status?.Report(s)), mine.Token); }
        catch
        {
            if (reading == mine) tree = null;
            throw;
        }
    }

    public void Forget()
    {
        reading?.Cancel();
        reading = null;
        tree = null;
    }

    public void Dispose()
    {
        lifetime.Cancel();
        tree = null;
    }
}
