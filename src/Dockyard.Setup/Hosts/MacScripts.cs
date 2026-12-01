using Dockyard.Core;
using static Dockyard.Hosts.MacBundles;
using static Dockyard.Hosts.MacLaunchd;
using static Dockyard.Hosts.MacLayout;

namespace Dockyard.Hosts;

// The shell scripts setup runs on a Mac with administrator rights, and the one that swaps an updated bundle in.
static class MacScripts
{
    public static string InstallDomainResolver => InstallResolver(MacLayout.DomainResolver);

    static string InstallResolver(string file) => $"mkdir -p /etc/resolver && printf 'nameserver 127.0.0.1\\nport {DomainDnsPort}\\n' > {file}";

    // A declared domain's name was checked by DeclaredDomains.Problem, so it is safe as a file name and in a shell.
    public static string DeclaredResolver(string domain) => $"/etc/resolver/{domain}";
    public static string InstallDeclaredResolver(string domain) => InstallResolver(DeclaredResolver(domain));

    // One administrator prompt: AppleScript runs the shell command with administrator privileges.
    public static string[] AdminShell(string command) =>
        ["-e", $"do shell script \"{command.Replace("\\", "\\\\").Replace("\"", "\\\"")}\" with administrator privileges"];
    public static readonly string[] SharedCommands = ["docker", "kind", "kubectl", "helm", "docker-credential-osxkeychain"];

    public static string InstallCliLink(string exe) => $"mkdir -p /usr/local/bin && ln -sfn {Shell.ShQuote(exe)} {CliLink}";
    public static string RemoveCliLink => $"case \"$(readlink {CliLink})\" in */.dockyard/cli/dockyard) rm -f {CliLink} ;; esac";

    // brewBin: where Homebrew's copy is, for when the tool came from there and this user has no copy of Dockyard's.
    public static string Wrapper(string uid, string binDir, string command, string? brewBin = null) =>
        $"#!/bin/sh\n[ \"$(id -u)\" = {uid} ] || {{ echo \"{command}: this is Dockyard for another account on this Mac\" >&2; exit 127; }}\n"
        + (brewBin is null ? "" : $"[ -x {Shell.ShQuote($"{binDir}/{command}")} ] || exec {Shell.ShQuote($"{brewBin}/{command}")} \"$@\"\n")
        + $"exec {Shell.ShQuote($"{binDir}/{command}")} \"$@\"\n";

    public static string PathsEntry(string uid, string binDir, string? brewBin = null) =>
        $"mkdir -p {SharedBinDir} && chown root:wheel /usr/local/dockyard {SharedBinDir} && chmod 755 /usr/local/dockyard {SharedBinDir} && "
        + string.Concat(SharedCommands.Select(c => $"printf '%s' {Shell.ShQuote(Wrapper(uid, binDir, c, brewBin))} > {SharedBinDir}/{c} && chmod 755 {SharedBinDir}/{c} && "))
        + $"echo {SharedBinDir} > /etc/paths.d/dockyard && chmod 644 /etc/paths.d/dockyard";

    public static bool WrappersAreCurrent(string uid, string binDir, string? brewBin, string sharedBinDir = SharedBinDir) =>
        SharedCommands.All(c => File.Exists(Path.Combine(sharedBinDir, c)) && File.ReadAllText(Path.Combine(sharedBinDir, c)) == Wrapper(uid, binDir, c, brewBin));

    // The CLI comes last: it is what finishes an uninstall that stopped halfway.
    public static List<string> AdministratorUninstall(bool pathEntry, bool resolver, bool socketDaemon, bool cliLink, string ourSocket, bool loopbackDaemon = false,
        IEnumerable<string>? declaredResolvers = null)
    {
        List<string> steps = [];
        if (pathEntry) steps.Add(RemovePathsEntry);
        if (resolver) steps.Add($"rm -f {MacLayout.DomainResolver}");
        foreach (var file in declaredResolvers ?? []) steps.Add($"rm -f {file}");
        if (loopbackDaemon) steps.Add(RemoveLoopbackDaemon);
        if (socketDaemon) steps.Add(RemoveSocketDaemon(ourSocket));
        if (cliLink) steps.Add(RemoveCliLink);
        return steps;
    }

    public const string RemovePathsEntry = "rm -f /etc/paths.d/dockyard; rm -rf /usr/local/dockyard";

    public static string SwapScript(int pid, string newBundle, string bundle, Func<string, bool> exists) => $"""
        #!/bin/sh
        while kill -0 {pid} 2>/dev/null; do sleep 0.2; done
        pkill -f {Shell.ShQuote(BundleAppsPattern(bundle, exists))}
        rm -rf {Shell.ShQuote(bundle + ".old")}
        mv {Shell.ShQuote(bundle)} {Shell.ShQuote(bundle + ".old")} && mv {Shell.ShQuote(newBundle)} {Shell.ShQuote(bundle)} && rm -rf {Shell.ShQuote(bundle + ".old")}
        {Shell.ShQuote(bundle + "/Contents/MacOS/" + DashboardName)} {GuestStep.Mode} >/dev/null 2>&1
        open {Shell.ShQuote(bundle)}

        """.ReplaceLineEndings("\n");
}
