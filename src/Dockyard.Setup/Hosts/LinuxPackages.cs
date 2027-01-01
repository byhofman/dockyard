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
            return CandidateVersion((await root.TryRun("env", "LANG=C", "apt-cache", "policy", tool.Command))?.Output ?? "");
        return SemVer.FindPlain((await root.TryRun("dnf", "-q", "repoquery", "--latest-limit=1", "--qf", "%{version}\n", tool.Command))?.Output);
    }

    internal static SemVer? CandidateVersion(string policy) =>
        policy.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("Candidate:", StringComparison.Ordinal)) is { } line
            ? SemVer.FindPlain(line)
            : null;

    // The setup script also takes away a copy Dockyard put in /usr/local/bin, which would come first on the PATH.
    public Task Install(Action<string> log, CliTool tool) => Install(log, tool, null);

    public Task Install(Action<string> log, CliTool tool, SemVer? version) => root.RunSetup(log, SetupArgs(tool, version));

    internal static string[] SetupArgs(CliTool tool, SemVer? version) =>
        ["add-tool", tool.Command, tool == Tools.Kubectl ? KubernetesMinor(version) : "", .. version is null ? [] : new[] { version.ToString() }];

    public Task Remove(Action<string> log, CliTool tool) => root.RunSetup(log, "remove-tool", tool.Command);

    // pkgs.k8s.io has a repository per minor version: Dockyard moves it along with its pin, or to a chosen version's.
    static string KubernetesMinor(SemVer? chosen) => (chosen ?? Tools.Pinned(Tools.Kubectl).Version) is var v ? $"{v.Major}.{v.Minor}" : "";
}
