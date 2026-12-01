using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using System.Text;

namespace Dockyard.Core;

// The elevated half of Dockyard: the UI starts a copy of itself with "runas" and tails its log file.
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
static partial class Elevation
{
    public const int RebootExitCode = 3010;
    public static readonly string[] Modes = ["--machine-install", "--machine-update", "--machine-uninstall", "--machine-dashboard", "--machine-component", "--machine-trust-ca", "--machine-untrust-ca", "--machine-daemon-json", "--machine-declare-domain", "--machine-remove-domain"];

    public static bool IsWorker(string[] args) => args.Any(a => Modes.Contains(a));

    public static bool IsElevated => new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    public static (string Sid, string Name) CurrentUser
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            return (identity.User!.Value, identity.Name);
        }
    }

    // The log path comes from the unelevated caller, which made the file. A link or junction on the way would turn this
    // elevated append into a write anywhere, so the file is not created here and must be the very path that was given.
    internal static FileStream OpenCallerLog(string path)
    {
        var expected = LongPath(Path.GetFullPath(path));
        var stream = new FileStream(expected, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        var actual = Read(buffer => GetFinalPathNameByHandle(stream.SafeFileHandle, buffer, Buffer, 0));
        if (actual.StartsWith(@"\\?\", StringComparison.Ordinal)) actual = actual[4..];
        if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
        {
            stream.Dispose();
            throw new UnauthorizedAccessException($"{path} leads somewhere else ({actual})");
        }
        stream.Seek(0, SeekOrigin.End);
        return stream;
    }

    static string LongPath(string path) => Read(buffer => GetLongPathName(path, buffer, Buffer)) is { Length: > 0 } full ? full : path;

    const int Buffer = 32768;

    static unsafe string Read(Func<nint, uint> call)
    {
        var buffer = new char[Buffer];
        fixed (char* start = buffer)
        {
            var length = call((nint)start);
            return length is > 0 and < Buffer ? new string(start, 0, (int)length) : "";
        }
    }

    [LibraryImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", SetLastError = true)]
    private static partial uint GetFinalPathNameByHandle(SafeFileHandle file, nint path, int length, uint flags);

    [LibraryImport("kernel32.dll", EntryPoint = "GetLongPathNameW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial uint GetLongPathName(string shortPath, nint longPath, int length);

    // Returns true when the worker reports a reboot is needed. localAssets: the folder --assets names, for a step that
    // installs Dockyard's own files.
    public static async Task<bool> Run(Action<string> log, string? localAssets, string mode, params string[] extra)
    {
        var logFile = Path.Combine(Path.GetTempPath(), $"dockyard-{Guid.NewGuid():N}.log");
        await File.WriteAllTextAsync(logFile, "");
        var worker = Start(mode, extra, localAssets, logFile, Environment.ProcessId);

        using (worker)
        using (var stream = new FileStream(logFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var reader = new StreamReader(stream, Encoding.UTF8))
        {
            while (true)
            {
                var exited = worker.HasExited;
                while (await reader.ReadLineAsync() is { } line) log(line);
                if (exited) break;
                await Task.Delay(250);
            }
            File.Delete(logFile);
            return worker.ExitCode switch
            {
                0 => false,
                RebootExitCode => true,
                _ => throw new InvalidOperationException("The administrator step failed (see the log)"),
            };
        }
    }

    static Process Start(string mode, string[] extra, string? localAssets, string logFile, int keepPid)
    {
        var (sid, name) = CurrentUser;
        string[] assets = localAssets is { } dir ? ["--assets", dir] : [];
        string[] args = [mode, .. extra, .. assets, "--user-sid", sid, "--user-name", name, "--log", logFile, "--keep-pid", keepPid.ToString()];
        try
        {
            return Process.Start(new ProcessStartInfo(WorkerExe(ThisApp.Current, File.Exists), string.Join(' ', args.Select(Shell.Quote)))
            {
                UseShellExecute = true,
                Verb = "runas",
            })!;
        }
        catch (Win32Exception ex)
        {
            throw Explain(ex);
        }
    }

    public const string Declined = "Administrator approval was declined";

    internal static InvalidOperationException Explain(Win32Exception ex) => ex.NativeErrorCode == 1223
        ? new InvalidOperationException(Declined)
        : new InvalidOperationException($"Could not ask for administrator rights ({ex.Message}). In a session without a desktop, run this from an elevated shell.");

    // Either app is its own worker, installed or run from a download. Anything else, such as the tray, asks whichever app is
    // installed; at least one always is.
    internal static string WorkerExe(RunningApp running, Func<string, bool> exists) =>
        ThisApp.IsApp(running) ? Paths.Self
        : exists(Paths.DockyardCliExe) ? Paths.DockyardCliExe
        : exists(Paths.DashboardExe) ? Paths.DashboardExe
        : Paths.Self;
}
