using Dockyard.Core;
using Dockyard.Hosts;

namespace Dockyard.Setup;

// Every setting a front end shows, with the words it shows them in and what it does.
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
    public const string UpdateCooldown = "update-cooldown";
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
        : OsRelease.ThisMachine()?.PackageManager is { } family ? family
        : "apt or dnf";

    // Grouped as a front end shows them: domains and HTTPS, then the engine, then the shell; the download source sits with
    // the tools in Tools.
    internal static IReadOnlyList<SettingDefinition> For(IReadOnlyList<EngineInfo> engines, IReadOnlyList<ShellSetup.Target>? shells = null, bool? vm = null) =>
        [.. Entries(engines, shells, vm).Select(s => s.Definition)];

    // Each setting once: its words, what reading it gives and what changing it does.
    internal static IReadOnlyList<Setting> Entries(IReadOnlyList<EngineInfo> engines, IReadOnlyList<ShellSetup.Target>? shells = null, bool? vm = null)
    {
        List<Setting> all =
        [
            new(new(ContainerDomains, "Container domains",
                "Each running container answers at http://name.dockyard.internal, and a cluster's ingress at host.cluster.dockyard.internal, without a published port.",
                SettingKind.Toggle, null, LinuxEngineOnly: true, NeedsAdmin: false, DomainsGroup),
                setup => Toggle(setup.Saved.ContainerDomains), (setup, value, progress) => setup.SetContainerDomains(value == On, progress)),
            new(new(TrustedHttps, "Trusted HTTPS for container domains",
                "Adds https to those names, with a certificate authority made on this computer and valid only for dockyard.internal. Your system asks to trust it.",
                SettingKind.Toggle, null, LinuxEngineOnly: true, NeedsAdmin: true, DomainsGroup),
                setup => Toggle(setup.Saved.HttpsEnabled), (setup, value, progress) => setup.SetTrustedHttps(value == On, progress)),
            Toggle(new(StartEngineAtLogon, "Start the active engine at logon",
                "When Dockyard starts at logon, it starts the engine that was in use.",
                SettingKind.Toggle, null, LinuxEngineOnly: false, NeedsAdmin: false, EngineGroup),
                s => s.StartActiveAtLogon, (s, on) => s.StartActiveAtLogon = on),
        ];
        // A Linux host's engine has no VM to give memory back from.
        if ((vm ?? !OperatingSystem.IsLinux()) && engines.Any(e => e.Engine == EngineId.Linux))
        {
            all.Add(Minutes(new(FreeMemoryWhenIdle, "Free memory when idle",
                "When no container has run and no docker command was connected for this long, the Linux engine gives its unused memory back to this computer.",
                SettingKind.Choice, FreeMemoryChoices.Select(c => c.Value).ToList(), LinuxEngineOnly: true, NeedsAdmin: false, EngineGroup,
                ChoiceTitles: FreeMemoryChoices.Select(c => c.Title).ToList()),
                s => s.FreeMemoryAfterMinutes, (s, minutes) => s.FreeMemoryAfterMinutes = minutes));
            all.Add(Minutes(new(StopEngineWhenIdle, "Stop the engine when idle",
                "After this long idle the Linux engine stops, and the next docker command starts it again. Dockyard's own apps do not start it.",
                SettingKind.Choice, StopEngineChoices.Select(c => c.Value).ToList(), LinuxEngineOnly: true, NeedsAdmin: false, EngineGroup,
                ChoiceTitles: StopEngineChoices.Select(c => c.Title).ToList()),
                s => s.StopEngineAfterMinutes, (s, minutes) => s.StopEngineAfterMinutes = minutes));
        }
        if (engines.Count > 1)
            all.Add(Toggle(new(StopOtherEngineOnSwitch, "Stop the other engine when switching",
                "Switching between the Linux and Windows engines stops the one you leave.",
                SettingKind.Toggle, null, LinuxEngineOnly: false, NeedsAdmin: false, EngineGroup),
                s => s.StopOtherOnSwitch, (s, on) => s.StopOtherOnSwitch = on));
        foreach (var engine in engines)
        {
            var id = engine.Engine;
            all.Add(new(new(EngineFilePrefix + engine.Id, $"{engine.Name} engine settings", EngineFileDescription(id),
                SettingKind.EngineFile, null, LinuxEngineOnly: false, NeedsAdmin: id == EngineId.Windows, EngineGroup),
                setup => setup.ReadEngineFile(id), (setup, value, progress) => setup.ApplyEngineFile(id, value, progress), id));
        }
        // The shells first: the two settings after them say they apply there.
        var chooses = shells is { Count: > 0 };
        if (chooses)
            all.Add(new(new(Shells, "Shells", ShellsDescription, SettingKind.Many, [.. shells!.Select(s => s.Id)], LinuxEngineOnly: false, NeedsAdmin: false, ShellGroup,
                ChoiceTitles: [.. shells!.Select(s => s.Title)]),
                setup => setup.ShellsValue(), (setup, value, progress) => setup.SetShells(value, progress)));
        all.Add(new(new(KubectlShell, "kubectl shortcuts in my shell", KubectlShellDescription(chooses), SettingKind.Toggle, null, LinuxEngineOnly: false, NeedsAdmin: false, ShellGroup),
            setup => Toggle(setup.Saved.KubectlShell), (setup, value, progress) => setup.SetKubectlShell(value == On, progress)));
        all.Add(new(new(Dockctx, "One cluster per terminal (dockctx)", DockctxDescription(chooses), SettingKind.Toggle, null, LinuxEngineOnly: false, NeedsAdmin: false, ShellGroup),
            setup => Toggle(setup.Saved.Dockctx), (setup, value, progress) => setup.SetDockctx(value == On, progress)));
        all.Add(new(new(Source, "Download source", "Where docker, kind, kubectl and helm come from. Changing it moves them at once.",
            SettingKind.Choice, [ToolSource.PackageManager.Argument(), ToolSource.Dockyard.Argument()], LinuxEngineOnly: false, NeedsAdmin: false, ToolsGroup,
            ChoiceTitles: [PackageManager, DockyardSource]),
            setup => setup.Saved.Source.Argument(), (setup, value, progress) => setup.SetSource(ToolSourceArgument.Parse(value.ToLowerInvariant())!.Value, progress)));
        all.Add(Toggle(new(IncludePrereleases, "Include prereleases",
            "Updates also offer betas and release candidates of Dockyard's own parts. Off keeps what is installed until a release is newer.",
            SettingKind.Toggle, null, LinuxEngineOnly: false, NeedsAdmin: false, ToolsGroup),
            s => s.IncludePrereleases, (s, on) => s.IncludePrereleases = on));
        all.Add(Minutes(new(UpdateCooldown, "Wait before offering updates",
            "A new release is offered only after Dockyard has known of it this long, so that a bad one is found by others first. Counted from the day this computer first saw it. Naming a component in dockyard update, or holding it at a version, skips the wait.",
            SettingKind.Choice, UpdateCooldownChoices.Select(c => c.Value).ToList(), LinuxEngineOnly: false, NeedsAdmin: false, ToolsGroup,
            ChoiceTitles: UpdateCooldownChoices.Select(c => c.Title).ToList()),
            s => s.UpdateCooldownDays, (s, days) => s.UpdateCooldownDays = days));
        return all;
    }

    // A setting that is only a value in settings.json.
    static Setting Saved(SettingDefinition definition, Func<Core.Settings, string> get, Action<Core.Settings, string> set) => new(definition,
        setup => get(setup.Saved),
        (setup, value, _) =>
        {
            set(setup.Saved, value);
            setup.Saved.Save();
            return Task.CompletedTask;
        });

    static Setting Toggle(SettingDefinition definition, Func<Core.Settings, bool> get, Action<Core.Settings, bool> set) =>
        Saved(definition, s => Toggle(get(s)), (s, value) => set(s, value == On));

    static Setting Minutes(SettingDefinition definition, Func<Core.Settings, int> get, Action<Core.Settings, int> set) =>
        Saved(definition, s => Minutes(get(s)), (s, value) => set(s, Minutes(value)));

    static string Toggle(bool on) => on ? On : Off;

    static string Minutes(int minutes) => minutes > 0 ? minutes.ToString(System.Globalization.CultureInfo.InvariantCulture) : Off;

    static int Minutes(string value) => value == Off ? 0 : int.Parse(value, System.Globalization.CultureInfo.InvariantCulture);

    // Minutes, as the CLI takes them; off is 0.
    internal static readonly IReadOnlyList<(string Value, string Title, int Minutes)> FreeMemoryChoices =
        [(Off, "Never", 0), ("5", "After 5 minutes", 5), ("15", "After 15 minutes", 15), ("30", "After 30 minutes", 30), ("60", "After 1 hour", 60)];

    // Days, as the CLI takes them; off is 0.
    internal static readonly IReadOnlyList<(string Value, string Title, int Days)> UpdateCooldownChoices =
        [(Off, "Offer at once", 0), ("1", "After 1 day", 1), ("3", "After 3 days", 3), ("7", "After 7 days", 7), ("14", "After 14 days", 14), ("30", "After 30 days", 30)];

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

    static string EngineFileDescription(EngineId engine) => engine == EngineId.Windows
        ? "C:\\ProgramData\\docker\\config\\daemon.json. Applying asks for administrator approval and restarts the engine if it runs."
        : "The engine's daemon.json. Dockyard adds \"dns\" and your proxy. Applying restarts the engine, which stops containers without a restart policy.";
}
