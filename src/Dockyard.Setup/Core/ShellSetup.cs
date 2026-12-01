using System.Collections.Concurrent;
using System.Runtime.Versioning;
using Microsoft.Win32;
using static Dockyard.Core.ShellTerminal;

namespace Dockyard.Core;

// Marked blocks in the shells' profiles, which Dockyard replaces when they change and takes out when their setting is off:
// kubectl as the CKAD exams have people set it up (k, its completion, and $do and $now for dry runs and forced deletes),
// which comes with kubectl; and dockctx, a shell pinned to one kube context, which comes with the dockyard command.
// They go into the shells the user chose, by id: bash, zsh, fish, pwsh, and on Windows powershell (5) and wsl:<distro>.
static class ShellSetup
{
    public enum Part { Kubectl, Dockctx }

    public static string Begin(Part part) => $"# >>> dockyard {Name(part)} >>>";
    public static string End(Part part) => $"# <<< dockyard {Name(part)} <<<";
    public static string Name(Part part) => part == Part.Kubectl ? "kubectl" : "dockctx";

    public enum Kind { Bash, Zsh, Fish, PowerShell }

    // How each shell uses them: PowerShell splats the array (kubectl run web --image nginx @do), the others expand it.
    public static string DoAndNow(Kind kind) => kind == Kind.PowerShell ? "@do and @now" : "$do and $now";
    public static string DoAndNowHere => DoAndNow(OperatingSystem.IsWindows() ? Kind.PowerShell : Kind.Bash);

    public static string Block(Part part, Kind kind) => part == Part.Kubectl ? KubectlBlock(kind) : string.Join('\n',
        Begin(part), kind == Kind.PowerShell ? "function dockctx { dockyard ctx @args }" : "alias dockctx='dockyard ctx'", End(part)) + "\n";

    static string KubectlBlock(Kind kind) => string.Join('\n', kind switch
    {
        Kind.Bash =>
        [
            Begin(Part.Kubectl),
            "alias k=kubectl",
            "if command -v kubectl >/dev/null 2>&1; then",
            "  source <(kubectl completion bash)",
            "  complete -o default -F __start_kubectl k",
            "fi",
            "export do=\"--dry-run=client -o yaml\"",
            "export now=\"--force --grace-period 0\"",
            End(Part.Kubectl),
        ],
        // zsh does not split a variable into words, so do and now are arrays; do is a reserved word, hence typeset.
        Kind.Zsh =>
        [
            Begin(Part.Kubectl),
            "alias k=kubectl",
            "if command -v kubectl >/dev/null 2>&1; then",
            "  (( $+functions[compdef] )) || { autoload -Uz compinit && compinit -C; }",
            "  source <(kubectl completion zsh)",
            "  compdef __start_kubectl k",
            "fi",
            "typeset -ga do=(--dry-run=client -o yaml)",
            "typeset -ga now=(--force --grace-period 0)",
            End(Part.Kubectl),
        ],
        // fish's alias wraps kubectl, so k completes as kubectl does; every fish variable is a list.
        Kind.Fish =>
        [
            Begin(Part.Kubectl),
            "alias k=kubectl",
            "if command -q kubectl",
            "    kubectl completion fish | source",
            "end",
            "set -g do --dry-run=client -o yaml",
            "set -g now --force --grace-period 0",
            End(Part.Kubectl),
        ],
        // A PowerShell array passed to a program becomes separate arguments.
        _ =>
        [
            Begin(Part.Kubectl),
            "Set-Alias -Name k -Value kubectl",
            "if (Get-Command kubectl -ErrorAction SilentlyContinue) {",
            "    kubectl completion powershell | Out-String | Invoke-Expression",
            "    Register-ArgumentCompleter -Native -CommandName k -ScriptBlock $__kubectlCompleterBlock",
            "}",
            "$do = @('--dry-run=client', '-o', 'yaml')",
            "$now = @('--force', '--grace-period', '0')",
            End(Part.Kubectl),
        ],
    }) + "\n";

    // The block in place of the one there was, or at the end; the rest of the file as it was, line endings too.
    public static string With(string? content, Part part, Kind kind)
    {
        var without = Without(content ?? "", part);
        var newline = without.Contains("\r\n") ? "\r\n" : "\n";
        var block = Block(part, kind).Replace("\n", newline);
        return without.Length == 0 ? block : without.TrimEnd('\r', '\n') + newline + newline + block;
    }

    static bool HasBlock(string? content, Part part) =>
        content is not null && content.IndexOf(Begin(part), StringComparison.Ordinal) is var start and >= 0 && content.IndexOf(End(part), start, StringComparison.Ordinal) >= 0;

    public static bool HasBrokenBlock(string content, Part part) =>
        content.IndexOf(Begin(part), StringComparison.Ordinal) is var start and >= 0 && content.IndexOf(End(part), start, StringComparison.Ordinal) < 0;

    public static string Without(string content, Part part)
    {
        var start = content.IndexOf(Begin(part), StringComparison.Ordinal);
        if (start < 0) return content;
        var end = content.IndexOf(End(part), start, StringComparison.Ordinal);
        if (end < 0) return content;
        end += End(part).Length;
        while (end < content.Length && content[end] is '\r' or '\n') end++;
        var before = content[..start].TrimEnd('\r', '\n');
        var after = content[end..];
        var newline = content.Contains("\r\n") ? "\r\n" : "\n";
        return before.Length == 0 ? after : after.Length == 0 ? before + newline : before + newline + newline + after;
    }

    // A shell to choose: Default is chosen until the user chooses, the system's own shell and those with a profile.
    public sealed record Target(string Id, string Title, bool Default);

    public const string WslPrefix = "wsl:";
    public static bool IsWsl(string id) => id.StartsWith(WslPrefix, StringComparison.Ordinal);

    // dockctx runs the dockyard command, which a WSL distro does not have.
    public static bool Carries(string id, Part part) => part == Part.Kubectl || !IsWsl(id);

    public static IReadOnlyList<Target> Available(ShellPlaces places)
    {
        List<Target> all = [];
        void Add(string id, bool system)
        {
            var profile = Profiles(id, places, all: false).Any(f => File.Exists(f.File));
            if (system || profile || places.Installed(id)) all.Add(new(id, Title(id, places.System), system || profile));
        }
        switch (places.System)
        {
            case Os.Windows:
                Add("pwsh", places.Installed("pwsh"));
                Add("powershell", true);
                Add("bash", false);
                foreach (var distro in places.WslDistros()) all.Add(new(WslPrefix + distro, Title(WslPrefix + distro, places.System), false));
                break;
            case Os.MacOS:
                Add("zsh", true);
                Add("bash", false);
                Add("fish", false);
                Add("pwsh", false);
                break;
            default:
                Add("bash", true);
                Add("zsh", false);
                Add("fish", false);
                Add("pwsh", false);
                break;
        }
        return all;
    }

    public static string Title(string id, Os system) => id switch
    {
        "pwsh" => system == Os.Windows ? "PowerShell 7" : "PowerShell",
        "powershell" => "Windows PowerShell 5",
        "bash" => system == Os.Windows ? "Git Bash" : "bash",
        _ when IsWsl(id) => $"WSL: {id[WslPrefix.Length..]}",
        _ => id,
    };

    // The profiles a shell reads. A WSL distro's are those of its user's login shell, or all three to take a block out of,
    // since that shell may have changed since.
    public static IEnumerable<(string File, Kind Kind)> Profiles(string id, ShellPlaces places, bool all)
    {
        var home = places.Home;
        switch (id)
        {
            case "pwsh":
                yield return (places.System == Os.Windows
                    ? Path.Combine(places.Documents, "PowerShell", "Microsoft.PowerShell_profile.ps1")
                    : Path.Combine(home, ".config", "powershell", "Microsoft.PowerShell_profile.ps1"), Kind.PowerShell);
                yield break;
            case "powershell":
                yield return (Path.Combine(places.Documents, "WindowsPowerShell", "Microsoft.PowerShell_profile.ps1"), Kind.PowerShell);
                yield break;
            case "bash": yield return (Path.Combine(home, ".bashrc"), Kind.Bash); yield break;
            case "zsh": yield return (Path.Combine(home, ".zshrc"), Kind.Zsh); yield break;
            case "fish": yield return (Path.Combine(home, ".config", "fish", "config.fish"), Kind.Fish); yield break;
        }
        if (!IsWsl(id)) yield break;
        var wsl = places.Wsl(id[WslPrefix.Length..]);
        (string File, Kind Kind)[] each =
        [
            (Path.Combine(wsl.Home, ".bashrc"), Kind.Bash),
            (Path.Combine(wsl.Home, ".zshrc"), Kind.Zsh),
            (Path.Combine(wsl.Home, ".config", "fish", "config.fish"), Kind.Fish),
        ];
        var login = Path.GetFileName(wsl.LoginShell) switch { "zsh" => Kind.Zsh, "fish" => Kind.Fish, _ => Kind.Bash };
        foreach (var profile in each.Where(p => all || p.Kind == login)) yield return profile;
    }

    // The profiles of these shells that should have the block and do not; a WSL distro that cannot be reached by its title.
    public static IEnumerable<string> Missing(Part part, IEnumerable<string> ids, ShellPlaces places)
    {
        foreach (var id in ids)
        {
            List<(string File, Kind Kind)> profiles;
            try { profiles = Profiles(id, places, all: false).ToList(); }
            catch (IOException) { profiles = []; }
            if (profiles.Count == 0 && IsWsl(id)) yield return Title(id, places.System);
            foreach (var (file, _) in profiles)
            {
                string? content = null;
                try { content = File.Exists(file) ? File.ReadAllText(file) : null; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                if (!HasBlock(content, part)) yield return file;
            }
        }
    }

    enum Change { Add, Remove }

    // Writes the block into these shells' profiles. A profile that cannot be written is said and skipped.
    public static void Add(Part part, IEnumerable<string> ids, Action<string> log, ShellPlaces places) => Apply(part, Change.Add, ids, log, places);

    // Takes the block out of every profile of these shells. A profile that cannot be written is said and skipped.
    public static void Remove(Part part, IEnumerable<string> ids, Action<string> log, ShellPlaces places) => Apply(part, Change.Remove, ids, log, places);

    static void Apply(Part part, Change change, IEnumerable<string> ids, Action<string> log, ShellPlaces places)
    {
        var enabled = change == Change.Add;
        foreach (var id in ids)
        {
            List<(string File, Kind Kind)> profiles;
            try { profiles = Profiles(id, places, all: !enabled).ToList(); }
            catch (IOException e)
            {
                log($"The shell setup for {Name(part)} in {Title(id, places.System)} was left as it is ({e.Message})");
                continue;
            }
            foreach (var (file, kind) in profiles)
                try { Apply(part, change, file, kind, log); }
                catch (UnauthorizedAccessException e) when (places.System == Os.Windows && enabled && kind == Kind.PowerShell)
                {
                    log($"The shell setup for {Name(part)} was not written to {file} ({e.Message}). When Controlled Folder Access is on, allow {Path.GetFileName(Environment.ProcessPath)} under Windows Security > Ransomware protection and switch the setting again, or paste this into your profile yourself:\n{Block(part, kind)}");
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log($"The shell setup for {Name(part)} in {file} was left as it is ({e.Message})"); }
        }
    }

    static void Apply(Part part, Change change, string file, Kind kind, Action<string> log)
    {
        var existing = File.Exists(file) ? File.ReadAllText(file) : null;
        if (existing is not null && HasBrokenBlock(existing, part))
        {
            log($"{file} has the start of Dockyard's {Name(part)} block without its end ({End(part)}); left as it is");
            return;
        }
        var updated = change == Change.Add ? With(existing, part, kind) : existing is null ? null : Without(existing, part);
        if (updated is null || updated == existing) return;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, updated);
        var what = part == Part.Kubectl ? $"kubectl set up in {file}: k, completion, {DoAndNow(kind)}" : $"dockctx set up in {file}";
        log(change == Change.Add ? what : $"Took Dockyard's {Name(part)} setup out of {file}");
    }
}

// A WSL distro's home folder as Windows reaches it, and its user's login shell.
sealed record WslHome(string Home, string LoginShell);

// Where this user's shells are: the system, the home and Documents folders, which shells are installed, and the WSL distros
// with a way into each. Tests give their own.
sealed record ShellPlaces(Os System, string Home, string Documents, Func<string, bool> Installed, Func<IReadOnlyList<string>> WslDistros, Func<string, WslHome> Wsl)
{
    public static ShellPlaces User => new(ThisSystem, Paths.UserProfile, Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        IsInstalled, () => OperatingSystem.IsWindows() ? WslShells.Distros() : [], distro => OperatingSystem.IsWindows() ? WslShells.Home(distro) : throw new IOException("WSL is Windows'"));

    static bool IsInstalled(string id)
    {
        if (!OperatingSystem.IsWindows()) return OnPath(id);
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        return id switch
        {
            "pwsh" => OnPath("pwsh") || File.Exists(Path.Combine(programFiles, "PowerShell", "7", "pwsh.exe")),
            // System32's bash.exe is WSL's; Git Bash is the one beside git.
            "bash" => File.Exists(Path.Combine(programFiles, "Git", "bin", "bash.exe"))
                || (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
                    .Any(dir => File.Exists(Path.Combine(dir, "git.exe")) && File.Exists(Path.Combine(dir, "..", "bin", "bash.exe"))),
            _ => false,
        };
    }
}

[SupportedOSPlatform("windows")]
static class WslShells
{
    // The user's distros as WSL registers them, without Dockyard's own and Docker Desktop's.
    public static IReadOnlyList<string> Distros()
    {
        using var lxss = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Lxss");
        if (lxss is null) return [];
        List<string> names = [];
        foreach (var guid in lxss.GetSubKeyNames())
        {
            using var key = lxss.OpenSubKey(guid);
            if (key?.GetValue("DistributionName") is string name && !string.Equals(name, Dockyard.Shared.WslPaths.DistroName, StringComparison.OrdinalIgnoreCase)
                && !name.StartsWith("docker-desktop", StringComparison.OrdinalIgnoreCase))
                names.Add(name);
        }
        return names.Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    static readonly ConcurrentDictionary<string, (WslHome Home, DateTime At)> Known = new(StringComparer.OrdinalIgnoreCase);

    // Starts the distro once a minute at most: writing a block and checking it afterwards ask the same.
    public static WslHome Home(string distro)
    {
        if (Known.TryGetValue(distro, out var known) && DateTime.UtcNow - known.At < TimeSpan.FromMinutes(1)) return known.Home;
        var r = Task.Run(() => Shell.Run("wsl.exe", ["-d", distro, "-e", "sh", "-c", "printf '%s\\n' \"$HOME\"; getent passwd \"$(id -un)\" | cut -d: -f7"], TimeSpan.FromSeconds(60)))
            .GetAwaiter().GetResult();
        var lines = r.Output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (r.ExitCode != 0 || lines.Length == 0 || !lines[0].StartsWith('/'))
            throw new IOException($"WSL could not start {distro}: {(r.Error + r.Output).Trim()}");
        var home = new WslHome(@"\\wsl$\" + distro + lines[0].Replace('/', '\\'), lines.Length > 1 ? lines[1] : "bash");
        Known[distro] = (home, DateTime.UtcNow);
        return home;
    }
}
