namespace Dockyard.Hosts;

sealed record OsRelease(string Id, IReadOnlyList<string> IdLike, string? Codename)
{
    public static OsRelease Parse(string text)
    {
        var values = text.Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith('#') && l.Contains('='))
            .Select(l => (Key: l[..l.IndexOf('=')], Value: l[(l.IndexOf('=') + 1)..].Trim('"', '\'')))
            .GroupBy(x => x.Key)
            .ToDictionary(g => g.Key, g => g.Last().Value);
        return new OsRelease(
            values.GetValueOrDefault("ID", "linux"),
            values.GetValueOrDefault("ID_LIKE", "").Split(' ', StringSplitOptions.RemoveEmptyEntries),
            values.GetValueOrDefault("UBUNTU_CODENAME") ?? values.GetValueOrDefault("VERSION_CODENAME"));
    }

    public static OsRelease? ThisMachine() => File.Exists("/etc/os-release") ? Parse(File.ReadAllText("/etc/os-release")) : null;

    // setup-linux.sh has the same mapping as a case statement; a test runs both on the same os-release files.
    public string? Family => new[] { Id }.Concat(IdLike).Select(FamilyOf).FirstOrDefault(f => f is not null);

    // Dockyard's own packages, and the kubectl and helm repositories, exist for these two only.
    public bool HasPackages => Family is "apt" or "dnf";

    public string? PackageManager => HasPackages ? Family : null;

    static string? FamilyOf(string id) => id switch
    {
        "ubuntu" or "debian" => "apt",
        "fedora" or "rhel" or "centos" => "dnf",
        "arch" => "pacman",
        "suse" or "sles" => "zypper",
        _ when id.StartsWith("opensuse", StringComparison.Ordinal) => "zypper",
        _ => null,
    };
}
