using Avalonia.Threading;
using Dockyard.Dashboard.Common;

namespace Dockyard.Dashboard.Features.Setup;

// A copy of a text in a folder only this user can read, open in the app the system uses for its kind of file, with every
// save there handed back. Applying stays with whoever owns the text: the copy is never the real file, which may be the
// administrator's or root's, or rendered by Dockyard before each engine start.
sealed class ExternalEdit : IDisposable
{
    readonly TimeSpan settle;
    readonly Action<string> open;
    readonly Action<string> saved;
    readonly object gate = new();
    FileSystemWatcher? watcher;
    CancellationTokenSource? pending;
    string? last;
    bool disposed;

    public ExternalEdit(string folder, string fileName, Action<string> saved, Action<string>? open = null, TimeSpan? settle = null)
    {
        Folder = folder;
        File = Path.Combine(folder, fileName);
        this.saved = saved;
        this.open = open ?? SystemApp.Open;
        this.settle = settle ?? TimeSpan.FromMilliseconds(250);
    }

    public string Folder { get; }
    public string File { get; }

    public static string FolderFor(string name) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Dockyard", "editing", name);

    // Writes the text as it is now and opens it; opening again after edits here takes those along.
    public void Open(string text)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        CreateFolder();
        lock (gate) last = text;
        var temp = File + ".new";
        System.IO.File.WriteAllText(temp, text);
        if (!OperatingSystem.IsWindows()) System.IO.File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        System.IO.File.Move(temp, File, overwrite: true);
        Watch();
        open(File);
    }

    void CreateFolder()
    {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(Folder);
        else Directory.CreateDirectory(Folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    // Editors save in place, or write another file and rename it over this one; either ends up here.
    void Watch()
    {
        if (watcher is not null) return;
        watcher = new FileSystemWatcher(Folder, Path.GetFileName(File)) { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName };
        watcher.Changed += (_, _) => Schedule();
        watcher.Created += (_, _) => Schedule();
        watcher.Renamed += (_, e) => { if (string.Equals(e.FullPath, File, StringComparison.OrdinalIgnoreCase)) Schedule(); };
        watcher.EnableRaisingEvents = true;
    }

    // A save comes as several events, and an editor may still hold the file at the first.
    void Schedule()
    {
        CancellationTokenSource next;
        lock (gate)
        {
            if (disposed) return;
            pending?.Cancel();
            pending = next = new CancellationTokenSource();
        }
        _ = ReadAfterSettling(next.Token);
    }

    async Task ReadAfterSettling(CancellationToken ct)
    {
        try
        {
            await Task.Delay(settle, ct);
            if (await Read(ct) is not { } text) return;
            lock (gate)
            {
                if (disposed || text == last) return;
                last = text;
            }
            Dispatcher.UIThread.Post(() => { if (!disposed) saved(text); });
        }
        catch (OperationCanceledException) { }
    }

    async Task<string?> Read(CancellationToken ct)
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            try { return await System.IO.File.ReadAllTextAsync(File, ct); }
            catch (FileNotFoundException) { return null; }
            catch (IOException) { await Task.Delay(settle, ct); }
        }
        return null;
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            pending?.Cancel();
        }
        watcher?.Dispose();
        try { Directory.Delete(Folder, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
