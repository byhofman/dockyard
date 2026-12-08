using System.Diagnostics;
using System.Text.Json;
using Dockyard.Core;
using Dockyard.Hosts;

namespace Dockyard.Setup;

// A step an app handed over and closed for: the command that finishes it leaves the result beside the settings and opens
// the app again, which shows it.
public static class HandedOver
{
    const string ExeVariable = "DOCKYARD_REOPEN";
    const string DoneVariable = "DOCKYARD_REOPEN_DONE";
    static readonly TimeSpan Fresh = TimeSpan.FromMinutes(30);

    static string FileIn(string folder) => Path.Combine(folder, "handed-over.json");

    internal static void Pass(ProcessStartInfo start, Reopen reopen)
    {
        start.Environment[ExeVariable] = reopen.Exe;
        start.Environment[DoneVariable] = reopen.Done;
    }

    // This run finishes a step the dashboard handed over and closed for, and Finish opens the dashboard again.
    internal static bool Reopens => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(ExeVariable));

    // Called by the CLI and the dashboard's command line with how their command ended; a run nobody handed over does nothing.
    public static int Finish(int code, string? error) =>
        Finish(code, error, Environment.GetEnvironmentVariable(ExeVariable), Environment.GetEnvironmentVariable(DoneVariable), Paths.SettingsDir, OpenDashboard);

    internal static int Finish(int code, string? error, string? exe, string? done, string folder, Action<string> open)
    {
        if (string.IsNullOrEmpty(exe) || done is null) return code;
        var ok = code == 0;
        var message = ok ? done : error is { Length: > 0 } ? error : $"It did not finish (exit code {code})";
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(FileIn(folder), JsonSerializer.Serialize(new HandedOverResult(ok, message, DateTimeOffset.UtcNow), HandedOverJson.Default.HandedOverResult));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        if (File.Exists(exe)) open(exe);
        return code;
    }

    // What a step handed over ended with, once: an old one is from a run long past and is only removed.
    public static HandedOverResult? Take(string folder)
    {
        var file = FileIn(folder);
        try
        {
            if (!File.Exists(file)) return null;
            var result = JsonSerializer.Deserialize(File.ReadAllText(file), HandedOverJson.Default.HandedOverResult);
            File.Delete(file);
            return result is not null && DateTimeOffset.UtcNow - result.At < Fresh ? result : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    // As setup starts it, which brings its window to the front: started straight from this process, which has no window,
    // it opened behind the one in use. It finds the result itself and shows it at Updates & components.
    static void OpenDashboard(string exe)
    {
        Environment.SetEnvironmentVariable(ExeVariable, null);
        Environment.SetEnvironmentVariable(DoneVariable, null);
        try { HostFactory.Create().StartDashboard(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }
}
