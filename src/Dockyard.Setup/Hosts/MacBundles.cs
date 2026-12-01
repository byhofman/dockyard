using System.Text.RegularExpressions;
using Dockyard.Core;
using static Dockyard.Hosts.MacLayout;

namespace Dockyard.Hosts;

// Where Dockyard's app bundles are on this Mac, which of their files run, and what they hold.
static class MacBundles
{
    // Where an app belongs: where it already is when that is an Applications folder, otherwise the bundle that is installed
    // (the dashboard's disk image puts it in /Applications), and ~/Applications only for a new one.
    public static string InstallLocation(string baseDirectory, string userApplications, string? existing = null, string bundleName = BundleName)
    {
        var bundle = Bundle(baseDirectory);
        var folder = bundle is null || Path.GetFileName(bundle) != bundleName ? null : Path.GetDirectoryName(bundle);
        return folder == "/Applications" || folder == userApplications ? bundle! : existing ?? Path.Combine(userApplications, bundleName);
    }

    // The login item's bundle (the dashboard's in an install from before the tray had one), then /Applications, then
    // ~/Applications.
    public static string? ExistingBundle(string? launchAgentPlist, string userApplications, string systemApplications = "/Applications") =>
        Existing(launchAgentPlist, userApplications, systemApplications, BundleName, BundleId);

    public static string? ExistingTrayBundle(string? launchAgentPlist, string userApplications, string systemApplications = "/Applications") =>
        Existing(launchAgentPlist, userApplications, systemApplications, TrayBundleName, TrayBundleId);

    static string? Existing(string? launchAgentPlist, string userApplications, string systemApplications, string name, string id)
    {
        List<string> candidates = [];
        if (LoginItemBundle(launchAgentPlist) is { } login) candidates.Add(login);
        candidates.Add(Path.Combine(systemApplications, name));
        candidates.Add(Path.Combine(userApplications, name));
        return candidates.FirstOrDefault(b => IsBundleOf(b, id));
    }

    static string? LoginItemBundle(string? launchAgentPlist) =>
        launchAgentPlist is not null && Regex.Match(launchAgentPlist, @"<string>([^<]+\.app)/Contents/MacOS/[^</]+</string>") is { Success: true } login
            ? login.Groups[1].Value : null;

    static string? LoginItemHere() => File.Exists(LaunchAgent) ? File.ReadAllText(LaunchAgent) : null;
    static string? ExistingBundleHere() => ExistingBundle(LoginItemHere(), UserApplications);

    // The dashboard's bundle is updated as a whole; the tray's is a component of its own.
    public static Release? BundleUpdate(IEnumerable<(Component Component, Release? Release)> batch) =>
        batch.Where(c => c.Component == Component.Dashboard).Select(c => c.Release).FirstOrDefault(r => r is not null);

    public static string BundleLocation => InstallLocation(AppContext.BaseDirectory, UserApplications, ExistingBundleHere());
    public static string TrayBundle => InstallLocation(AppContext.BaseDirectory, UserApplications, ExistingTrayBundle(LoginItemHere(), UserApplications), TrayBundleName);

    // The files of the dashboard's bundle that is or will be installed. The bare dockyard-macos-arm64 a one-liner downloads
    // is no bundle, and it installs into ~/Applications like any other run.
    public static string AppBase => AppBaseFor(AppContext.BaseDirectory, UserApplications, ExistingBundleHere());
    public static string AppBaseFor(string baseDirectory, string userApplications, string? existing = null) =>
        Path.Combine(InstallLocation(baseDirectory, userApplications, existing), "Contents", "MacOS");

    public static string TrayBase => Path.Combine(TrayBundle, "Contents", "MacOS");
    public static string InstalledExe => Path.Combine(TrayBase, TrayExeName);

    public static bool IsInstalled(Func<string, bool> exists) =>
        exists(VmConfig) && exists(Docker) && ThisApp.EitherInstalled(exists, CliExe, Path.Combine(AppBase, DashboardName));

    // Before the tray had a bundle of its own it was the dashboard's executable, named Dockyard; such a bundle is replaced
    // whole, which also stops that tray.
    public const string EmbeddedTrayName = "Dockyard";
    public static bool EmbedsTray(Func<string, bool> exists, string appBase) => exists(Path.Combine(appBase, EmbeddedTrayName));

    public static string ProcessPattern(string executable) => ProcessPatterns.Executable(executable);

    // A bundle's dashboard, and the tray of a bundle from before the tray had its own, but never its dockyard-host. With the
    // whole command line to match, a space ends the name, so the old tray's bare "Dockyard" is asked for only where it is.
    public static string BundleAppsPattern(string bundle, Func<string, bool> exists)
    {
        var macos = bundle + "/Contents/MacOS/";
        string[] names = EmbedsTray(exists, macos) ? [DashboardName, EmbeddedTrayName] : [DashboardName];
        return "^" + ProcessPatterns.Ere(macos) + "(" + string.Join('|', names.Select(ProcessPatterns.Ere)) + ")( |$)";
    }

    public static string HelperWhere(Func<string, bool> exists, string appBase) =>
        exists(Path.Combine(appBase, "dockyard-host")) ? Path.Combine(appBase, "dockyard-host") : OwnHelper;
    public static string AssetsWhere(Func<string, bool> directoryExists, string appBase)
    {
        var resources = Path.GetFullPath(Path.Combine(appBase, "..", "Resources", "vm"));
        return directoryExists(resources) ? resources
            : directoryExists(Path.Combine(appBase, "vm")) ? Path.Combine(appBase, "vm")
            : OwnAssets;
    }
    public static string Helper => HelperWhere(File.Exists, AppBase);
    public static string Assets => AssetsWhere(Directory.Exists, AppBase);
    public static bool HasBundleHelper => File.Exists(Path.Combine(AppBase, "dockyard-host"));

    // The running app goes last, so that it is there to finish an uninstall that stopped halfway.
    public static IReadOnlyList<string> AppFilesToRemove(IReadOnlyList<string> bundles, string running)
    {
        string[] all = [BinDir, OwnHostDir, OwnAssets, .. bundles, CliDir];
        return [.. all.OrderBy(path => running.StartsWith(path + "/", StringComparison.Ordinal))];
    }

    public static bool HasDashboardIn(string macosDir) => File.Exists(Path.Combine(macosDir, DashboardName));

    public static SemVer? BundleVersion(string infoPlist)
    {
        var m = Regex.Match(infoPlist, @"<key>CFBundleShortVersionString</key>\s*<string>([^<]+)</string>");
        return m.Success ? SemVer.Find(m.Groups[1].Value) : null;
    }

    // Everything that is a Dockyard app bundle, the dashboard's and the tray's: where the login item points, either
    // Applications folder, and what an interrupted install or update left next to them. A setup run from a download only
    // knows its own default otherwise.
    public static IReadOnlyList<string> InstalledBundles(string? launchAgentPlist, string userApplications, string systemApplications = "/Applications")
    {
        List<string> candidates = [];
        foreach (var folder in new[] { userApplications, systemApplications })
            foreach (var bundle in new[] { BundleName, TrayBundleName })
                candidates.AddRange(new[] { bundle, bundle + ".new", bundle + ".old" }.Select(name => Path.Combine(folder, name)));
        if (LoginItemBundle(launchAgentPlist) is { } login) candidates.Add(login);
        return candidates.Distinct().Where(b => IsBundleOf(b, BundleId) || IsBundleOf(b, TrayBundleId)).ToList();
    }

    static bool IsBundleOf(string bundle, string id)
    {
        var plist = Path.Combine(bundle, "Contents", "Info.plist");
        return File.Exists(plist) && File.ReadAllText(plist).Contains($"<string>{id}</string>", StringComparison.Ordinal);
    }

    public static string? Bundle(string baseDirectory)
    {
        var contents = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(baseDirectory));
        var bundle = contents is null ? null : Path.GetDirectoryName(contents);
        return bundle is not null && bundle.EndsWith(".app", StringComparison.Ordinal) ? bundle : null;
    }
}
