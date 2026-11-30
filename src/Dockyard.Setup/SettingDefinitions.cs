using Dockyard.Core;
using Dockyard.Hosts;

namespace Dockyard.Setup;

// Every setting a front end shows, with the words it shows them in. What setting one does is DockyardSetup.SetSetting's.
public static class SettingDefinitions
{
    public const string ContainerDomains = "container-domains";
    public const string TrustedHttps = "trusted-https";
    public const string StartEngineAtLogon = "start-engine-at-logon";
    public const string StopOtherEngineOnSwitch = "stop-other-engine-on-switch";
    public const string KubectlShell = "kubectl-shell";
    public const string Dockctx = "dockctx";
    public const string Shells = "shells";
    public const string Source = "source";
    public const string IncludePrereleases = "include-prereleases";
    public const string FreeMemoryWhenIdle = "free-memory-when-idle";
    public const string StopEngineWhenIdle = "stop-engine-when-idle";
    public const string EngineFilePrefix = "engine-file:";
    public const string On = "on";
    public const string Off = "off";
    public const string DockyardSource = "Dockyard";
    public const string DomainsGroup = "Domains";
    public const string EngineGroup = "Engine";
    public const string ShellGroup = "Shell";
    public const string ToolsGroup = "Updates & components";

    static readonly Lazy<IReadOnlyList<SettingDefinition>> ThisMachine = new(() => For(HostFactory.Create().Engines, ShellSetup.Available(ShellPlaces.User)));

    // This computer's settings.
    public static IReadOnlyList<SettingDefinition> All => ThisMachine.Value;

    // Where Linux is the only engine, as on macOS and Linux, saying a setting is for it tells nothing.
    public static bool ShowsLinuxEngineOnly(SettingDefinition definition) => ShowsLinuxEngineOnly(definition, OperatingSystem.IsWindows());

    public static bool ShowsLinuxEngineOnly(SettingDefinition definition, bool windows) => definition.LinuxEngineOnly && windows;

    // The package manager's name, as the first choice of the source setting.
    public static string PackageManager => OperatingSystem.IsWindows() ? "winget"
        : OperatingSystem.IsMacOS() ? "Homebrew"
        : File.Exists("/etc/os-release") && OsRelease.Parse(File.ReadAllText("/etc/os-release")).PackageManager is { } family ? family
        : "apt or dnf";

    // Grouped as a front end shows them: domains and HTTPS, then the engine, then the shell; the download source sits with
    // the tools in Tools.
    internal static IReadOnlyList<SettingDefinition> For(IReadOnlyList<EngineInfo> engines, IReadOnlyList<ShellSetup.Target>? shells = null, bool? vm = null)
    {
        List<SettingDefinition> all =
        [
            new(ContainerDomains, "Container domains",
                "Each running container answers at http://name.dockyard.internal, and a cluster's ingress at host.cluster.dockyard.internal, without a published port.",
                SettingKind.Toggle, null, LinuxEngineOnly: true, NeedsAdmin: false, DomainsGroup),
            new(TrustedHttps, "Trusted HTTPS for container domains",
                "Adds https to those names, with a certificate authority made on this computer and valid only for dockyard.internal. Your system asks to trust it.",
                SettingKind.Toggle, null, LinuxEngineOnly: true, NeedsAdmin: true, DomainsGroup),
            new(StartEngineAtLogon, "Start the active engine at logon",
                "When Dockyard starts at logon, it starts the engine that was in use.",
                SettingKind.Toggle, null, LinuxEngineOnly: false, NeedsAdmin: false, EngineGroup),
        ];
        // A Linux host's engine has no VM to give memory back from.
        if ((vm ?? !OperatingSystem.IsLinux()) && engines.Any(e => e.Id == EngineSettings.Linux))
        {
            all.Add(new(FreeMemoryWhenIdle, "Free memory when idle",
                "When no container has run and no docker command was connected for this long, the Linux engine gives its unused memory back to this computer.",
                SettingKind.Choice, FreeMemoryChoices.Select(c => c.Value).ToList(), LinuxEngineOnly: true, NeedsAdmin: false, EngineGroup,
                ChoiceTitles: FreeMemoryChoices.Select(c => c.Title).ToList()));
            all.Add(new(StopEngineWhenIdle, "Stop the engine when idle",
                "After this long idle the Linux engine stops, and the next docker command starts it again. Dockyard's own apps do not start it.",
                SettingKind.Choice, StopEngineChoices.Select(c => c.Value).ToList(), LinuxEngineOnly: true, NeedsAdmin: false, EngineGroup,
                ChoiceTitles: StopEngineChoices.Select(c => c.Title).ToList()));
        }
        if (engines.Count > 1)
            all.Add(new(StopOtherEngineOnSwitch, "Stop the other engine when switching",
                "Switching between the Linux and Windows engines stops the one you leave.",
                SettingKind.Toggle, null, LinuxEngineOnly: false, NeedsAdmin: false, EngineGroup));
        foreach (var engine in engines)
            all.Add(new(EngineFilePrefix + engine.Id, $"{engine.Name} engine settings", EngineFileDescription(engine.Id),
                SettingKind.EngineFile, null, LinuxEngineOnly: false, NeedsAdmin: engine.Id == EngineSettings.Windows, EngineGroup));
        // The shells first: the two settings after them say they apply there.
        var chooses = shells is { Count: > 0 };
        if (chooses)
            all.Add(new(Shells, "Shells", ShellsDescription, SettingKind.Many, [.. shells!.Select(s => s.Id)], LinuxEngineOnly: false, NeedsAdmin: false, ShellGroup,
                ChoiceTitles: [.. shells!.Select(s => s.Title)]));
        all.Add(new(KubectlShell, "kubectl shortcuts in my shell", KubectlShellDescription(chooses), SettingKind.Toggle, null, LinuxEngineOnly: false, NeedsAdmin: false, ShellGroup));
        all.Add(new(Dockctx, "One cluster per terminal (dockctx)", DockctxDescription(chooses), SettingKind.Toggle, null, LinuxEngineOnly: false, NeedsAdmin: false, ShellGroup));
        all.Add(new(Source, "Download source", "Where docker, kind, kubectl and helm come from. Changing it moves them at once.",
            SettingKind.Choice, [ToolSource.PackageManager.Argument(), ToolSource.Dockyard.Argument()], LinuxEngineOnly: false, NeedsAdmin: false, ToolsGroup,
            ChoiceTitles: [PackageManager, DockyardSource]));
        all.Add(new(IncludePrereleases, "Include prereleases",
            "Updates also offer betas and release candidates of Dockyard's own parts. Off keeps what is installed until a release is newer.",
            SettingKind.Toggle, null, LinuxEngineOnly: false, NeedsAdmin: false, ToolsGroup));
        return all;
    }

    // Minutes, as the CLI takes them; off is 0.
    internal static readonly IReadOnlyList<(string Value, string Title, int Minutes)> FreeMemoryChoices =
        [(Off, "Never", 0), ("5", "After 5 minutes", 5), ("15", "After 15 minutes", 15), ("30", "After 30 minutes", 30), ("60", "After 1 hour", 60)];

    internal static readonly IReadOnlyList<(string Value, string Title, int Minutes)> StopEngineChoices =
        [(Off, "Never", 0), ("30", "After 30 minutes", 30), ("60", "After 1 hour", 60), ("120", "After 2 hours", 120), ("240", "After 4 hours", 240)];

    static string Where(bool chooses) => chooses ? "In the shells ticked above." : "In your shell's profile.";

    static string KubectlShellDescription(bool chooses) =>
        $"Type k for kubectl, with Tab completing its commands, and {ShellSetup.DoAndNowHere} for dry runs and forced deletes. {Where(chooses)}";

    static string DockctxDescription(bool chooses) =>
        $"dockctx dev opens a terminal on the dev cluster alone and leaves your other terminals as they were. {Where(chooses)}";

    static string ShellsDescription => OperatingSystem.IsWindows()
        ? "Where the two settings below apply. A WSL distro gets kubectl's shortcuts in its login shell (bash, zsh or fish), not dockctx, which needs the dockyard command. A shell taken off the list loses both."
        : "Where the two settings below apply. A shell taken off the list loses both.";

    static string EngineFileDescription(string engine) => engine == EngineSettings.Windows
        ? "C:\\ProgramData\\docker\\config\\daemon.json. Applying asks for administrator approval and restarts the engine if it runs."
        : "The engine's daemon.json. Dockyard adds \"dns\" and your proxy. Applying restarts the engine, which stops containers without a restart policy.";
}
