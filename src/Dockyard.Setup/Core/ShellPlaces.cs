using static Dockyard.Core.ShellTerminal;

namespace Dockyard.Core;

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
