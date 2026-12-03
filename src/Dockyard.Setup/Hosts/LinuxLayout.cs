using Dockyard.Core;

namespace Dockyard.Hosts;

// Where the apps live: each in a folder of its own, packaged in /usr/lib or, without apt or dnf, from its tarball in the
// user's home. The tray is an app of its own too, with the Skia and HarfBuzz libraries next to it.
static class LinuxLayout
{
    public const string PackageDir = "/usr/lib/dockyard";
    public const string DashboardPackageDir = "/usr/lib/dockyard-dashboard";
    public const string TrayPackageDir = "/usr/lib/dockyard-tray";
    static string HomeLib => Path.Combine(Paths.UserProfile, ".local", "lib");
    public static string HomeDir => Path.Combine(HomeLib, "dockyard");
    public static string DashboardHomeDir => Path.Combine(HomeLib, "dockyard-dashboard");
    public static string TrayHomeDir => Path.Combine(HomeLib, "dockyard-tray");
    public static string HomeLink => Path.Combine(Paths.UserProfile, ".local", "bin", "dockyard");
    public const string TrayName = "dockyard-tray";
    public const string DashboardName = "dockyard-dashboard";
    public const string Cli = "dockyard-cli";

    // An app is where its own program is: a file left behind in the packaged folder does not hide a tarball's app in the
    // home folder.
    static string AppDirWhere(Func<string, bool> exists, string packageDir, string homeDir, string exe) =>
        exists(Path.Combine(packageDir, exe)) ? packageDir : homeDir;
    public static string CliDirWhere(Func<string, bool> exists) => AppDirWhere(exists, PackageDir, HomeDir, Cli);
    public static string DashboardDirWhere(Func<string, bool> exists) => AppDirWhere(exists, DashboardPackageDir, DashboardHomeDir, DashboardName);
    public static string TrayDirWhere(Func<string, bool> exists) => AppDirWhere(exists, TrayPackageDir, TrayHomeDir, TrayName);

    public static string CliDir => CliDirWhere(File.Exists);
    public static string DashboardDir => DashboardDirWhere(File.Exists);
    public static string TrayDir => TrayDirWhere(File.Exists);
    public static string InstalledExe => Path.Combine(TrayDir, TrayName);
    public static string Dashboard => Path.Combine(DashboardDir, DashboardName);
    // Launchers start the dashboard by its whole path, often with --section <name>.
    public static string DashboardProcesses => ProcessPatterns.Executable($"{DashboardPackageDir}/{DashboardName}", $"{DashboardHomeDir}/{DashboardName}");
    // The tray by its whole path, in either folder, with or without arguments.
    public static string TrayProcesses => ProcessPatterns.Executable($"{TrayPackageDir}/{TrayName}", $"{TrayHomeDir}/{TrayName}");
    public static string CliExe => Path.Combine(CliDir, Cli);
    public const string InstalledMarker = "/etc/dockyard/installed";
    public const string PolkitRule = "/etc/polkit-1/rules.d/50-dockyard.rules";

    // The polkit rules folder is closed to normal users, so setup leaves a marker they can see.
    public static bool IsInstalled(Func<string, bool> exists) =>
        (exists(InstalledMarker) || exists(PolkitRule))
        && ThisApp.EitherInstalled(exists, Path.Combine(CliDirWhere(exists), Cli), Path.Combine(DashboardDirWhere(exists), DashboardName));

    // A tarball's version, next to the app it belongs to.
    public static string VersionFileIn(string appDir) => Path.Combine(appDir, "version");

    // What a tarball's folder holds that the new tarball does not, such as the tray an app carried before it was a tarball
    // of its own.
    public static IEnumerable<string> FilesNotIn(IEnumerable<string> installed, IEnumerable<string> incoming)
    {
        var names = incoming.Select(Path.GetFileName).Append("version").ToHashSet(StringComparer.Ordinal);
        return installed.Where(f => !names.Contains(Path.GetFileName(f)));
    }

    // The trays the two apps carried before the tray was a package of its own: one still running from them would run from
    // files their new package or tarball no longer has.
    public static string EmbeddedTrays => ProcessPatterns.Executable([.. new[] { PackageDir, DashboardPackageDir, HomeDir, DashboardHomeDir }.Select(dir => $"{dir}/{TrayName}")]);

    // Setup puts in place the apps chosen that are not there yet, and the app it runs as, from a download, brings its own
    // version along; an app left out goes.
    public static AppChanges AppsToChange(RunningApp running, bool runsFromInstall, AppChoice cli, AppChoice dashboard, AppChoice tray)
    {
        bool Place(AppChoice app, RunningApp own) => app.Wanted && (!app.There || running == own && !runsFromInstall);
        return new(Place(cli, RunningApp.Cli), Place(dashboard, RunningApp.Dashboard), Place(tray, RunningApp.Tray),
            !cli.Wanted && cli.There, !dashboard.Wanted && dashboard.There, !tray.Wanted && tray.There);
    }

    public readonly record struct AppChoice(bool Wanted, bool There);
    public readonly record struct AppChanges(bool PlaceCli, bool PlaceDashboard, bool PlaceTray, bool RemoveCli, bool RemoveDashboard, bool RemoveTray);

    // The running app's folder last: it is what finishes an uninstall that stopped halfway.
    public static IReadOnlyList<string> HomeDirsToRemove(string running) =>
        [.. new[] { TrayHomeDir, HomeDir, DashboardHomeDir }.OrderBy(dir => running.StartsWith(dir + "/", StringComparison.Ordinal))];

    public static string DashboardPackage(string? packageManager) =>
        packageManager == "dnf" ? @"^dockyard-dashboard-[\d.]+-1\.x86_64\.rpm$" : @"^dockyard-dashboard_[\d.]+_amd64\.deb$";
    public static string TrayPackage(string? packageManager) =>
        packageManager == "dnf" ? @"^dockyard-tray-[\d.]+-1\.x86_64\.rpm$" : @"^dockyard-tray_[\d.]+_amd64\.deb$";
    public static string AppPackage(string? packageManager) =>
        packageManager == "dnf" ? @"^dockyard-[\d.]+-1\.x86_64\.rpm$" : @"^dockyard_[\d.]+_amd64\.deb$";
    // Each app's tarball holds one folder: the app and the libraries it loads.
    public const string Tarball = @"^Dockyard-[\d.]+-linux-x64\.tar\.gz$";
    public const string DashboardTarball = @"^dockyard-dashboard-[\d.]+-linux-x64\.tar\.gz$";
    public const string TrayTarball = @"^dockyard-tray-[\d.]+-linux-x64\.tar\.gz$";
    public const string CredentialHelper = "/usr/local/bin/docker-credential-secretservice";

    public static bool HasDisplay(string? display, string? waylandDisplay) =>
        !string.IsNullOrEmpty(display) || !string.IsNullOrEmpty(waylandDisplay);
}
