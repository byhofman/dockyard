using System.ComponentModel;
using System.Diagnostics;

namespace Dockyard.Dashboard.Common;

// Opens a file in the app the system opens its kind of file with.
static class SystemApp
{
    const int NoAssociation = 1155;

    // Where no app is set for the kind, Windows asks which one and a Mac takes its default text editor.
    public static void Open(string file)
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
}
