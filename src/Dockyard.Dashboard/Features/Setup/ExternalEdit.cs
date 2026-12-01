using System.ComponentModel;
using System.Diagnostics;
using Avalonia.Threading;

namespace Dockyard.Dashboard.Features.Setup;

// A copy of a text in a folder only this user can read, open in the app the system uses for its kind of file, with every
// save there handed back. Applying stays with whoever owns the text: the copy is never the real file, which may be the
// administrator's or root's, or rendered by Dockyard before each engine start.
sealed class ExternalEdit : IDisposable
{
    static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(250);

    readonly Action<string> open;
    readonly Action<string> saved;
    readonly object gate = new();
    FileSystemWatcher? watcher;
    CancellationTokenSource? pending;
    string? last;
    bool disposed;

    public ExternalEdit(string folder, string fileName, Action<string> saved, Action<string>? open = null)
    {
        Folder = folder;
        File = Path.Combine(folder, fileName);
        this.saved = saved;
        this.open = open ?? OpenWithSystem;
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
            await Task.Delay(Settle, ct);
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
            catch (IOException) { await Task.Delay(Settle, ct); }
        }
        return null;
    }

    // The app the system opens .json files with; where none is set, Windows asks which one.
    static void OpenWithSystem(string file)
    {
        if (OperatingSystem.IsWindows())
        {
            try { Process.Start(new ProcessStartInfo(file) { UseShellExecute = true })?.Dispose(); }
            catch (Win32Exception e) when (e.NativeErrorCode == NoAssociation)
            {
                Process.Start(new ProcessStartInfo(file) { UseShellExecute = true, Verb = "openas" })?.Dispose();
            }
            return;
        }
        if (OperatingSystem.IsMacOS())
        {
            // The default text editor where nothing is set for .json.
            if (Run("open", file) is not null) Fail(file, Run("open", "-t", file));
        }
        else Fail(file, Run("xdg-open", file));
    }

    static void Fail(string file, string? error)
    {
        if (error is not null) throw new InvalidOperationException($"No app opened {Path.GetFileName(file)}: {error}");
    }

    // Null when it worked, otherwise what it said.
    static string? Run(string exe, params string[] args)
    {
        var info = new ProcessStartInfo(exe, args) { UseShellExecute = false, RedirectStandardError = true };
        using var process = Process.Start(info) ?? throw new InvalidOperationException($"Could not start {exe}");
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromSeconds(10)) || process.ExitCode == 0) return null;
        return error.Result.Trim() is { Length: > 0 } text ? text : $"{exe} ended with {process.ExitCode}";
    }

    const int NoAssociation = 1155;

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
