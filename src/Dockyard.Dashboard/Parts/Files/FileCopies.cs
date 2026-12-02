using Dockyard.Dashboard.Common;

namespace Dockyard.Dashboard.Parts.Files;

// Files copied out of a container to look at in the app the system opens them with. A copy is read-only, in a folder only
// this user can read, and is never written back: the container keeps its own. The copies go when this does.
sealed class FileCopies(Func<string, Stream, CancellationToken, Task> saveTo, Action<string>? open = null) : IDisposable
{
    readonly Action<string> open = open ?? SystemApp.Open;
    readonly object gate = new();
    int count;
    bool disposed;

    public string Folder { get; init; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Dockyard", "copies", Guid.NewGuid().ToString("N")[..12]);

    // Each copy gets a folder of its own, so an app that still holds an earlier one is never in the way, and keeps the
    // file's name, so the app sees its kind.
    public async Task<string> OpenAsync(string path, CancellationToken ct = default)
    {
        string folder;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            folder = Path.Combine(Folder, (++count).ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        var name = path.TrimEnd('/')[(path.TrimEnd('/').LastIndexOf('/') + 1)..];
        if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.Trim('.').Length == 0) name = "file";
        CreatePrivate(Folder);
        CreatePrivate(folder);
        var file = Path.Combine(folder, name);
        try
        {
            await using var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write);
            await saveTo(path, stream, ct);
        }
        catch
        {
            File.Delete(file);
            throw;
        }
        if (OperatingSystem.IsWindows()) File.SetAttributes(file, FileAttributes.ReadOnly);
        else File.SetUnixFileMode(file, UnixFileMode.UserRead);
        open(file);
        return file;
    }

    static void CreatePrivate(string folder)
    {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(folder);
        else Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
        }
        if (!Directory.Exists(Folder)) return;
        try
        {
            foreach (var file in Directory.EnumerateFiles(Folder, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(Folder, recursive: true);
        }
        // An app may still hold a copy open.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
