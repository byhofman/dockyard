using System.Runtime.Versioning;
using Dockyard.Core;

namespace Dockyard.Hosts;

// kubectl from the Kubernetes project's own apt or dnf repository, helm from Helm's apt repository or the distribution's
// dnf one, so `apt upgrade` and `dnf upgrade` keep them current. kind has no repository.
[SupportedOSPlatform("linux")]
sealed class LinuxPackages(LinuxRoot root) : IPackageManager
{
    static string? Family => OsRelease.ThisMachine()?.PackageManager;

    public string Name => Family ?? "apt or dnf";

    public bool Carries(CliTool tool) => tool == Tools.Kubectl || tool == Tools.Helm;

    public static bool CanChoose(CliTool tool) => Family is "apt" or "dnf" && (tool == Tools.Kubectl || tool == Tools.Helm);

    public Task<bool> IsAvailable() => Task.FromResult(Family is "apt" or "dnf");

    public async Task<SemVer?> Installed(CliTool tool)
    {
        if (Family == "apt")
        {
            var r = await root.TryRun("dpkg-query", "-W", "-f", "${db:Status-Status} ${Version}", tool.Command);
            return r is { ExitCode: 0 } && r.Output.StartsWith("installed ", StringComparison.Ordinal) ? SemVer.FindPlain(r.Output) : null;
        }
        var rpm = await root.TryRun("rpm", "-q", "--qf", "%{VERSION}", tool.Command);
        return rpm is { ExitCode: 0 } ? SemVer.FindPlain(rpm.Output) : null;
    }

    public async Task<SemVer?> Available(CliTool tool)
    {
        if (Family == "apt")
            return Newest(tool, CandidateVersion((await root.TryRun("env", "LANG=C", "apt-cache", "policy", tool.Command))?.Output ?? ""));
        return Newest(tool, SemVer.FindPlain((await root.TryRun("dnf", "-q", "repoquery", "--latest-limit=1", "--qf", "%{version}\n", tool.Command))?.Output));
    }

    // The repository of an older minor version, where a chosen kubectl left it, does not know of the one Dockyard moves to.
    internal static SemVer? Newest(CliTool tool, SemVer? candidate) =>
        tool == Tools.Kubectl && candidate is not null && Tools.Pinned(tool).Version is var pin && candidate < new SemVer(pin.Major, pin.Minor, 0) ? pin : candidate;

    internal static SemVer? CandidateVersion(string policy) =>
        policy.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("Candidate:", StringComparison.Ordinal)) is { } line
            ? SemVer.FindPlain(line)
            : null;

    // The setup script also takes away a copy Dockyard put in /usr/local/bin, which would come first on the PATH.
    public Task Install(Action<string> log, CliTool tool) => Install(log, tool, null);

    public async Task Install(Action<string> log, CliTool tool, SemVer? version) => await root.RunSetup(log, SetupArgs(tool, version, await Installed(tool)));

    internal static string[] SetupArgs(CliTool tool, SemVer? version, SemVer? installed) =>
        ["add-tool", tool.Command, tool == Tools.Kubectl ? KubernetesMinor(version, installed) : "", .. version is null ? [] : new[] { version.ToString() }];

    public Task Remove(Action<string> log, CliTool tool) => root.RunSetup(log, "remove-tool", tool.Command);

    // pkgs.k8s.io has a repository per minor version: Dockyard moves it along with its pin, or to a chosen version's, and
    // leaves a newer kubectl at its own.
    static string KubernetesMinor(SemVer? chosen, SemVer? installed)
    {
        var pin = Tools.Pinned(Tools.Kubectl).Version;
        var v = chosen ?? (installed is not null && installed > pin ? installed : pin);
        return $"{v.Major}.{v.Minor}";
    }
}
