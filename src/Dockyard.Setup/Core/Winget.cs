namespace Dockyard.Core;

// winget's portable packages for the whole machine, in Program Files where only administrators write: Dockyard runs it in
// its administrator step, and excludes exactly those files from Defender's rule against files too new to be common, as it
// does for its own. A tool Windows still will not run counts as not installed, and the Dockyard source's takes its place.
sealed class Winget(ICommandRunner runner, Action<IReadOnlyList<string>>? exclude = null) : IPackageManager
{
    // Success as winget reports it: nothing newer to install, already installed, or not installed at all.
    const int NoApplicableUpgrade = unchecked((int)0x8A15002B);
    const int AlreadyInstalled = unchecked((int)0x8A150061);
    const int NotInstalled = unchecked((int)0x8A150014);
    const int NoSuchVersion = unchecked((int)0x8A150017);

    static string LocalAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    static string ProgramFiles => Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
    static readonly string[] LinkDirs = [Path.Combine(ProgramFiles, "WinGet", "Links")];
    public static readonly string MachinePackages = Path.Combine(ProgramFiles, "WinGet", "Packages");
    static readonly string[] UserLinkDirs = [Path.Combine(LocalAppData, "Microsoft", "WinGet", "Links")];
    static readonly string[] UserPackageDirs = [Path.Combine(LocalAppData, "Microsoft", "WinGet", "Packages")];

    // The App Installer alias: an elevated process does not always have WindowsApps on its PATH.
    static string Exe => Path.Combine(LocalAppData, "Microsoft", "WindowsApps", "winget.exe") is var alias && File.Exists(alias) ? alias : "winget";

    public string Name => "winget";

    public static string? Command(CliTool tool) => Command(tool, LinkDirs, [MachinePackages]);

    // One the user installed for themselves: it takes over once the machine's is in place.
    public static string? UserCommand(CliTool tool) => Command(tool, UserLinkDirs, UserPackageDirs);

    // A link where winget could make one; the file in the package's own folder, which has the command's name too, otherwise.
    internal static string? Command(CliTool tool, IEnumerable<string> linkDirs, IEnumerable<string> packageDirs) =>
        linkDirs.Select(d => Path.Combine(d, tool.Command + ".exe")).FirstOrDefault(File.Exists)
        ?? Files(tool, packageDirs).FirstOrDefault();

    static IEnumerable<string> Files(CliTool tool, IEnumerable<string> packageDirs) => packageDirs.Where(Directory.Exists)
        .SelectMany(d => Directory.EnumerateDirectories(d, tool.Winget + "_*"))
        .SelectMany(d => Directory.EnumerateFiles(d, tool.Command + ".exe", SearchOption.AllDirectories));

    // What Defender has to let run: the files themselves, which the links point at.
    public static IReadOnlyList<string> MachineFiles(CliTool tool) => Files(tool, [MachinePackages]).ToList();

    public async Task<bool> IsAvailable()
    {
        try { return (await runner.Run(Exe, "--version")).ExitCode == 0; }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    public Task<SemVer?> Installed(CliTool tool) => LinkLost(tool, LinkDirs, [MachinePackages]) ? Task.FromResult<SemVer?>(null) : VersionOf(Command(tool), tool);

    // winget removes a package's link before it replaces the package, and a replacement that fails, as when a running
    // process holds the folder, leaves the files without the link: the command is then on no PATH, which is not installed.
    // Docker's plugins get no link, each is found in its own package folder, so a missing one is nothing lost.
    internal static bool LinkLost(CliTool tool, IEnumerable<string> linkDirs, IEnumerable<string> packageDirs) =>
        tool.Id is not (Component.Compose or Component.Buildx) && linkDirs.Any(Directory.Exists) && !linkDirs.Any(d => File.Exists(Path.Combine(d, tool.Command + ".exe"))) && Files(tool, packageDirs).Any();

    async Task<SemVer?> VersionOf(string? command, CliTool tool)
    {
        if (command is null) return null;
        try { return await ExeVersions.Of(command, async () => (await runner.Run(command, tool.VersionArgs)).Output); }
        catch (System.ComponentModel.Win32Exception) { return null; }
    }

    public async Task<SemVer?> Available(CliTool tool) =>
        VersionAfterId((await runner.Run(Exe, "search", "--id", tool.Winget, "--exact", "--source", "winget", "--accept-source-agreements", "--disable-interactivity")).Output, tool.Winget);

    public async Task<bool?> HasVersion(CliTool tool, SemVer version) =>
        (await runner.Run(Exe, "show", "--id", tool.Winget, "--exact", "--source", "winget", "--version", version.ToString(), "--accept-source-agreements", "--disable-interactivity")).ExitCode != NoSuchVersion;

    public Task Install(Action<string> log, CliTool tool) => Install(log, tool, null);

    // version: that one instead of the newest, also when it is older than the installed one.
    public async Task Install(Action<string> log, CliTool tool, SemVer? version)
    {
        log($"{tool.Title}: winget install --scope machine {tool.Winget}{(version is null ? "" : " --version " + version)}");
        var hadLink = !LinkLost(tool, LinkDirs, [MachinePackages]) && Command(tool) is { } before && before.StartsWith(LinkDirs[0], StringComparison.OrdinalIgnoreCase);
        string[] chosen = version is null ? [] : ["--version", version.ToString(), "--force"];
        var r = await runner.Run(Exe, ["install", "--id", tool.Winget, "--exact", "--source", "winget", "--scope", "machine", "--silent",
            "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity", .. chosen]);
        if (r.ExitCode is not (0 or NoApplicableUpgrade or AlreadyInstalled))
        {
            if (hadLink) RestoreLink(log, tool);
            throw new InvalidOperationException($"winget could not install {tool.Winget} ({r.ExitCode:X8}): {LastLine(r)}");
        }
        if (Command(tool) is null) throw new InvalidOperationException($"winget installed {tool.Winget} but left no {tool.Command} command");
        exclude?.Invoke(MachineFiles(tool));
        // Defender takes a moment to apply a new exclusion.
        for (var attempt = 0; await Installed(tool) is null; attempt++)
        {
            if (attempt == 5) throw new InvalidOperationException($"Windows does not let winget's {tool.Command} run, likely Defender's rule against files too new to be common");
            await Task.Delay(TimeSpan.FromSeconds(2));
        }
    }

    // winget removes the link before it replaces the package, and leaves it removed when the replacing fails: the package that
    // is still there gets its link back, so that its command works as it did.
    void RestoreLink(Action<string> log, CliTool tool)
    {
        if (!LinkLost(tool, LinkDirs, [MachinePackages]) || Files(tool, [MachinePackages]).FirstOrDefault() is not { } file) return;
        try
        {
            File.CreateSymbolicLink(Path.Combine(LinkDirs[0], tool.FileName), file);
            log($"{tool.Title}: the link winget removed is back");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log($"{tool.Title}: the link winget removed could not be put back ({e.Message})");
        }
    }

    public async Task Remove(Action<string> log, CliTool tool)
    {
        var r = await runner.Run(Exe, "uninstall", "--id", tool.Winget, "--exact", "--source", "winget", "--scope", "machine", "--silent",
            "--accept-source-agreements", "--disable-interactivity");
        if (r.ExitCode is not (0 or NotInstalled))
            throw new InvalidOperationException($"winget could not remove {tool.Winget} ({r.ExitCode:X8}): {LastLine(r)}");
        log($"Removed {tool.Title} (winget {tool.Winget})");
    }

    // The user's copy, from a process without administrator rights, which is the only kind winget lets remove it.
    public async Task RemoveUserCopy(Action<string> log, CliTool tool)
    {
        if (UserCommand(tool) is null) return;
        var r = await runner.Run(Exe, "uninstall", "--id", tool.Winget, "--exact", "--source", "winget", "--scope", "user", "--silent",
            "--accept-source-agreements", "--disable-interactivity");
        if (r.ExitCode is 0 or NotInstalled) log($"{tool.Title}: the copy winget installed for you makes way for the machine's");
        else log($"{tool.Title}: winget could not remove the copy it installed for you ({r.ExitCode:X8}); the machine's comes first on the PATH");
    }

    // winget's tables are in the display language, so the version is taken from what follows the id on its row.
    internal static SemVer? VersionAfterId(string output, string id)
    {
        foreach (var line in output.Split('\n', '\r'))
        {
            var at = line.IndexOf(" " + id + " ", StringComparison.OrdinalIgnoreCase);
            if (at >= 0) return SemVer.FindPlain(line[(at + id.Length + 2)..]);
        }
        return null;
    }

    static string LastLine(ShellResult r) => (r.Output + "\n" + r.Error).Split('\n', '\r').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0) ?? "";
}
