using Dockyard.Core;
using static Dockyard.Hosts.MacLayout;

namespace Dockyard.Hosts;

// The launchd jobs Dockyard runs on a Mac: their plists and the launchctl commands that load and unload them.
static class MacLaunchd
{
    public static string HostAgentPlist(string helper, string config, bool atLogin) => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0">
        <dict>
            <key>Label</key>
            <string>{HostLabel}</string>
            <key>ProgramArguments</key>
            <array>
                <string>{Escape(helper)}</string>
                <string>run</string>
                <string>--config</string>
                <string>{Escape(config)}</string>
            </array>
            <key>RunAtLoad</key>
            <{(atLogin ? "true" : "false")}/>
            <key>KeepAlive</key>
            <dict>
                <key>SuccessfulExit</key>
                <false/>
            </dict>
            <key>StandardErrorPath</key>
            <string>{Escape(HostLog)}</string>
            <key>ProcessType</key>
            <string>Interactive</string>
        </dict>
        </plist>
        """;

    // bootout first only when the plist changed: a loaded job keeps the definition it was loaded with. bootout returns
    // while the job still stops its VM, and a bootstrap meanwhile fails, which left the engine stopped with nothing to
    // start it again; so it waits until launchd no longer knows the job.
    public static string StartHost(bool changed) =>
        (changed ? $"launchctl bootout gui/$(id -u)/{HostLabel} 2>/dev/null; i=0; while launchctl print gui/$(id -u)/{HostLabel} >/dev/null 2>&1 && [ $i -lt 150 ]; do sleep 0.2; i=$((i + 1)); done; " : "")
        + $"launchctl bootstrap gui/$(id -u) {Quote(HostAgent)} 2>/dev/null; launchctl kickstart gui/$(id -u)/{HostLabel}";
    public static string RemoveHost => $"launchctl bootout gui/$(id -u)/{HostLabel} 2>/dev/null; rm -f {Quote(HostAgent)}";

    static string Quote(string s) => "'" + s.Replace("'", "'\\''") + "'";

    public static string LaunchAgentPlist(string exe) => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0">
        <dict>
            <key>Label</key>
            <string>{LaunchAgentLabel}</string>
            <key>ProgramArguments</key>
            <array>
                <string>{Escape(exe)}</string>
            </array>
            <key>RunAtLoad</key>
            <true/>
            <key>ProcessType</key>
            <string>Interactive</string>
        </dict>
        </plist>

        """.ReplaceLineEndings("\n");

    public enum SocketUse { Free, Ours, SomeoneElse }

    // Nothing here takes the path from another Docker app: its link stays, even one that points at nothing while that app is stopped.
    public static SocketUse SystemSocketUse(string? linkTarget, bool exists, string ourSocket) =>
        linkTarget == ourSocket ? SocketUse.Ours
        : linkTarget is null && !exists ? SocketUse.Free
        : SocketUse.SomeoneElse;

    // macOS clears /var/run at every boot, so one link made at install would be gone after the first restart.
    public static string SocketDaemonPlist(string ourSocket)
    {
        var link = $"[ -e {SystemSocket} ] || [ -L {SystemSocket} ] || ln -s {Shell.ShQuote(ourSocket)} {SystemSocket}";
        return $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
            <plist version="1.0">
            <dict>
                <key>Label</key>
                <string>{SocketDaemonLabel}</string>
                <key>ProgramArguments</key>
                <array>
                    <string>/bin/sh</string>
                    <string>-c</string>
                    <string>{Escape(link)}</string>
                </array>
                <key>RunAtLoad</key>
                <true/>
            </dict>
            </plist>

            """.ReplaceLineEndings("\n");
    }

    // The content goes in the script itself: a file of this user's to copy could be changed between writing it and root
    // copying it.
    public static string InstallSocketDaemon(string plist) =>
        $"printf '%s' {Shell.ShQuote(plist)} > {SocketDaemon} && chown root:wheel {SocketDaemon} && chmod 644 {SocketDaemon} && "
        + $"(launchctl bootout system/{SocketDaemonLabel} 2>/dev/null; launchctl bootstrap system {SocketDaemon})";

    public static string RemoveSocketDaemon(string ourSocket) =>
        $"launchctl bootout system/{SocketDaemonLabel} 2>/dev/null; rm -f {SocketDaemon}; "
        + $"if [ \"$(readlink {SystemSocket})\" = {Shell.ShQuote(ourSocket)} ]; then rm -f {SystemSocket}; fi";

    // Only 127.0.0.1 is on lo0 at boot, so the domain address needs adding again after every restart.
    public static string LoopbackDaemonPlist => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0">
        <dict>
            <key>Label</key>
            <string>{LoopbackDaemonLabel}</string>
            <key>ProgramArguments</key>
            <array>
                <string>/sbin/ifconfig</string>
                <string>lo0</string>
                <string>alias</string>
                <string>{DomainAddress}</string>
                <string>up</string>
            </array>
            <key>RunAtLoad</key>
            <true/>
        </dict>
        </plist>

        """.ReplaceLineEndings("\n");

    public static string InstallLoopbackDaemon =>
        $"printf '%s' {Shell.ShQuote(LoopbackDaemonPlist)} > {LoopbackDaemon} && chown root:wheel {LoopbackDaemon} && chmod 644 {LoopbackDaemon} && "
        + $"(launchctl bootout system/{LoopbackDaemonLabel} 2>/dev/null; launchctl bootstrap system {LoopbackDaemon})";

    public static string RemoveLoopbackDaemon =>
        $"launchctl bootout system/{LoopbackDaemonLabel} 2>/dev/null; rm -f {LoopbackDaemon}; ifconfig lo0 -alias {DomainAddress} 2>/dev/null; true";

    static string Escape(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
}
