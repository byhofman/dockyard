using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Dockyard.Dashboard.Common;

// Whether the OS asks apps to leave out animations: Windows' "Animation effects", macOS' "Reduce motion", GNOME's
// enable-animations. Avalonia does not say.
static partial class ReducedMotion
{
    public static bool Asked()
    {
        try
        {
            if (OperatingSystem.IsWindows()) return SystemParametersInfo(GetClientAreaAnimation, 0, out var on, 0) && on == 0;
            if (OperatingSystem.IsMacOS()) return MacReducesMotion();
            if (OperatingSystem.IsLinux()) return GnomeAnimations() == "false";
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or System.ComponentModel.Win32Exception or InvalidOperationException) { }
        return false;
    }

    const uint GetClientAreaAnimation = 0x1042;
    const string ObjC = "/usr/lib/libobjc.A.dylib";

    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SystemParametersInfo(uint action, uint param, out int value, uint winIni);

    [LibraryImport(ObjC, EntryPoint = "objc_getClass", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint Class(string name);

    [LibraryImport(ObjC, EntryPoint = "sel_registerName", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint Selector(string name);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial nint Send(nint receiver, nint selector);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static partial bool SendForBool(nint receiver, nint selector);

    static bool MacReducesMotion()
    {
        var workspace = Send(Class("NSWorkspace"), Selector("sharedWorkspace"));
        return workspace != 0 && SendForBool(workspace, Selector("accessibilityDisplayShouldReduceMotion"));
    }

    static string? GnomeAnimations()
    {
        var info = new ProcessStartInfo("gsettings", "get org.gnome.desktop.interface enable-animations") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        using var process = Process.Start(info);
        if (process is null) return null;
        var output = process.StandardOutput.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromSeconds(2))) { process.Kill(); return null; }
        return output.Result.Trim();
    }
}
