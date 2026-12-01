using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Dockyard.Agent;

// What the Mac asks of the VM itself: its clock set after a sleep, and a clean power-off.
static partial class GuestSystem
{
    public static void SetClock(long unixNs, Action<string> log)
    {
        var spec = new Timespec { Seconds = unixNs / 1_000_000_000, Nanoseconds = unixNs % 1_000_000_000 };
        if (clock_settime(0, ref spec) != 0) log($"clock_settime failed: {Marshal.GetLastPInvokeError()}");
        else log("clock set from host");
    }

    public static async Task PowerOff(Action<string> log)
    {
        log("stop requested");
        foreach (var p in Process.GetProcessesByName("dockerd"))
        {
            using (p)
            {
                await Processes.Exit("kill", ["-TERM", p.Id.ToString()]);
                await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20)).ContinueWith(_ => { });
            }
        }
        await Processes.Exit("sync", []);
        await Processes.Exit("poweroff", []);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Timespec
    {
        public long Seconds;
        public long Nanoseconds;
    }

    [LibraryImport("libc", SetLastError = true)]
    private static partial int clock_settime(int clock, ref Timespec spec);
}
