using System.Runtime.Versioning;
using Dockyard.Core;

namespace Dockyard.Hosts;

// Installing, changing and uninstalling on Windows. The machine-wide part runs in MachineSetup, in this process when it is
// elevated and otherwise through an elevated copy of it; the rest is the user's, in UserSetup.
[SupportedOSPlatform("windows")]
static class WindowsSetup
{
    // The user's choice is read here and handed on: the administrator step may run under another account's settings.
    static ToolSource Source => Settings.Load().Source;
    static IReadOnlyDictionary<Component, SemVer> Versions => TargetVersions.All(Settings.Load());
    static string[] SourceArgs => ["--source", Source.Argument(), .. TargetVersions.Arguments(Versions)];
    // The elevated step may run from the installed copy, so the file to install is named by the process that asks.
    static string? RunningCli => ThisApp.Current == RunningApp.Cli ? Paths.Self : null;

    public static async Task<bool> MachineInstall(ComponentReleases releases, PinnedDownloads pinned, Action<string> log, bool dashboard, IReadOnlyCollection<Component> without)
    {
        if (!Elevation.IsElevated)
        {
            // The file stays open without sharing delete, so nothing can rename it and put another in its place before the
            // elevated step has copied it.
            using var held = RunningCli is { } cli && MachineSetup.InstallsCli(without) ? new FileStream(cli, FileMode.Open, FileAccess.Read, FileShare.Read) : null;
            return await Elevation.Run(log, releases.LocalAssets, "--machine-install", [.. MachineInstallArgs(dashboard, without, Source.Argument(), RunningCli), .. TargetVersions.Arguments(Versions)]);
        }
        var (sid, name) = Elevation.CurrentUser;
        return await MachineSetup.Install(releases, pinned, log, sid, name, Environment.ProcessId, engineOnly: !dashboard, without, Source, MachineSetup.InstallsCli(without) ? RunningCli : null, Versions);
    }

    // The same machine step whichever app asks: only the CLI brings a file of its own, itself, and only when it is chosen.
    internal static IReadOnlyList<string> MachineInstallArgs(bool dashboard, IReadOnlyCollection<Component> without, string source, string? runningCli) =>
    [
        .. dashboard ? Array.Empty<string>() : ["--engine-only"],
        .. without.Count > 0 ? new[] { "--without", string.Join(',', without.Select(ComponentIds.Name)) } : [],
        "--source", source,
        .. MachineSetup.InstallsCli(without) && runningCli is { } cli ? new[] { "--cli-file", cli } : [],
    ];

    public static async Task MachineUninstall(Action<string> log, IReadOnlyCollection<Component> keep)
    {
        if (Elevation.IsElevated) await MachineSetup.Uninstall(log, Environment.ProcessId, keep);
        else await Elevation.Run(log, null, "--machine-uninstall", keep.Count == 0 ? [] : ["--keep", string.Join(',', keep.Select(ComponentIds.Name))]);
    }

    public static async Task MachineComponent(ComponentReleases releases, PinnedDownloads pinned, Action<string> log, Component component, bool installed)
    {
        if (Elevation.IsElevated)
        {
            var (sid, name) = Elevation.CurrentUser;
            await MachineSetup.SetComponent(releases, pinned, log, component, installed, sid, name, Source, Versions, Environment.ProcessId);
        }
        else await Elevation.Run(log, releases.LocalAssets, "--machine-component", [ComponentIds.Name(component), installed ? "add" : "remove", .. SourceArgs]);
    }

    // The elevated step downloads the release itself, into a folder only administrators can write: one downloaded here could
    // be swapped by any program of this user between its checksum and the copy into Program Files.
    public static Task UpdateCli(ComponentReleases releases, PinnedDownloads pinned, Action<string> log, Release release) => MachineUpdate(releases, pinned, log, Component.DockyardCli, release);

    public static Task UpdateTray(ComponentReleases releases, PinnedDownloads pinned, Action<string> log, Release release) => MachineUpdate(releases, pinned, log, Component.Tray, release);

    static async Task MachineUpdate(ComponentReleases releases, PinnedDownloads pinned, Action<string> log, Component component, Release release)
    {
        if (Elevation.IsElevated) await MachineSetup.Update(releases, pinned, log, component, release.Tag, Environment.ProcessId, Source, Versions);
        else await Elevation.Run(log, releases.LocalAssets, "--machine-update", ComponentIds.Name(component), "--tag", release.Tag);
    }

    public static Task MachineUpdate(ComponentReleases releases, Action<string> log, IReadOnlyCollection<Component> components) =>
        Elevation.Run(log, releases.LocalAssets, "--machine-update", [string.Join(',', components.Select(ComponentIds.Name)), .. SourceArgs]);

    internal static string[] DashboardArgs(bool installed, IReadOnlyDictionary<Component, SemVer> versions) =>
        installed ? ["add", .. TargetVersions.Arguments(versions)] : ["remove"];

    public static async Task SetDashboard(ComponentReleases releases, Action<string> log, bool installed)
    {
        if (Elevation.IsElevated) await MachineSetup.SetDashboard(releases, log, installed, Environment.ProcessId);
        else await Elevation.Run(log, releases.LocalAssets, "--machine-dashboard", DashboardArgs(installed, Versions));
    }

    public static async Task UpdateDashboard(ComponentReleases releases, Action<string> log, Release release)
    {
        if (Elevation.IsElevated) await MachineSetup.UpdateDashboard(releases, log, release.Tag, Environment.ProcessId);
        else await Elevation.Run(log, releases.LocalAssets, "--machine-dashboard", "update", "--tag", release.Tag);
    }

    // The machine's store: the current user's would show its own dialog from an elevated process nobody is watching, and
    // setup's administrator approval is the prompt that explains itself.
    public static Task<bool> TrustCa(Action<string> log, string certificateFile) => Trusting(async () =>
    {
        var pem = await File.ReadAllTextAsync(certificateFile);
        if (Elevation.IsElevated) MachineTrust.TrustCa(log, pem);
        // The certificate itself and not its path: approval can come from another administrator's account, which
        // cannot read this user's owner-only folder.
        else await Elevation.Run(log, null, "--machine-trust-ca", MachineTrust.EncodeCertificate(pem));
    });

    // A declined approval is the person's answer, which the setting shows and stays off for; any other failure leaves
    // HTTPS on with a certificate browsers warn about.
    internal static async Task<bool> Trusting(Func<Task> trust)
    {
        try
        {
            await trust();
            return true;
        }
        catch (InvalidOperationException e) when (e.Message == Elevation.Declined) { throw; }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or System.Security.Cryptography.CryptographicException)
        {
            return false;
        }
    }

    public static async Task UntrustCa(Action<string> log, string certificateFile)
    {
        if (Elevation.IsElevated) MachineTrust.UntrustCa(log);
        else if (File.Exists(certificateFile)) await Elevation.Run(log, null, "--machine-untrust-ca", "all");
    }

    // The root and the NRPT rule in one administrator step, so the domain is approved once. Unlike trusted HTTPS, a step
    // that fails leaves the domain undeclared: half of it would send names to Dockyard that browsers then refuse.
    public static async Task<bool> DeclareDomain(Action<string> log, string domain, string certificateFile)
    {
        var pem = await File.ReadAllTextAsync(certificateFile);
        if (Elevation.IsElevated) await MachineTrust.DeclareDomain(log, domain, pem);
        else await Elevation.Run(log, null, "--machine-declare-domain", domain, MachineTrust.EncodeCertificate(pem));
        return true;
    }

    public static async Task RemoveDomain(Action<string> log, string domain)
    {
        if (Elevation.IsElevated) await MachineTrust.RemoveDomain(log, domain);
        else await Elevation.Run(log, null, "--machine-remove-domain", domain);
    }
}
