using System.Numerics;
using System.Text.RegularExpressions;

namespace Dockyard.Core;

// A version as semver 2.0 orders it: major.minor.patch, then a prerelease such as beta.2 that comes before the release
// itself. Build metadata (+sha) plays no part. A plain System.Version converts to it, as the versions of other tools do.
sealed partial class SemVer : IComparable<SemVer>, IEquatable<SemVer>
{
    public SemVer(int major, int minor, int patch, string? prerelease = null)
    {
        Major = major;
        Minor = minor;
        Patch = patch;
        Prerelease = string.IsNullOrEmpty(prerelease) ? null : prerelease;
    }

    public int Major { get; }
    public int Minor { get; }
    public int Patch { get; }
    public string? Prerelease { get; }
    public bool IsPrerelease => Prerelease is not null;

    // The first major.minor.patch in the text, with the prerelease right after it; null when there is none.
    public static SemVer? Find(string? text)
    {
        var m = text is null ? null : Pattern().Match(text);
        if (m is not { Success: true }) return null;
        return int.TryParse(m.Groups[1].Value, out var major) && int.TryParse(m.Groups[2].Value, out var minor) && int.TryParse(m.Groups[3].Value, out var patch)
            ? new(major, minor, patch, m.Groups[4].Success ? m.Groups[4].Value : null)
            : null;
    }

    // major.minor.patch only: a package's -1~ubuntu or another tool's -rc is no prerelease to order by.
    public static SemVer? FindPlain(string? text) => Find(text) is { } v ? new SemVer(v.Major, v.Minor, v.Patch) : null;

    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(v))]
    public static implicit operator SemVer?(Version? v) => v is null ? null : new(v.Major, v.Minor, Math.Max(v.Build, 0));

    public int CompareTo(SemVer? other)
    {
        if (other is null) return 1;
        var core = (Major, Minor, Patch).CompareTo((other.Major, other.Minor, other.Patch));
        if (core != 0) return core;
        if (Prerelease is null || other.Prerelease is null) return (Prerelease is null).CompareTo(other.Prerelease is null);
        var mine = Prerelease.Split('.');
        var theirs = other.Prerelease.Split('.');
        for (var i = 0; i < Math.Min(mine.Length, theirs.Length); i++)
        {
            var order = CompareIdentifier(mine[i], theirs[i]);
            if (order != 0) return order;
        }
        return mine.Length.CompareTo(theirs.Length);
    }

    static int CompareIdentifier(string a, string b)
    {
        var aNumber = Number(a);
        var bNumber = Number(b);
        if (aNumber && bNumber) return BigInteger.Parse(a).CompareTo(BigInteger.Parse(b));
        if (aNumber != bNumber) return aNumber ? -1 : 1;
        return string.CompareOrdinal(a, b);
    }

    static bool Number(string identifier) => identifier.All(char.IsAsciiDigit);

    public bool Equals(SemVer? other) => other is not null && CompareTo(other) == 0;
    public override bool Equals(object? obj) => obj is SemVer other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(Major, Minor, Patch);
    public override string ToString() => $"{Major}.{Minor}.{Patch}{(Prerelease is null ? "" : "-" + Prerelease)}";

    public static bool operator ==(SemVer? a, SemVer? b) => a is null ? b is null : a.Equals(b);
    public static bool operator !=(SemVer? a, SemVer? b) => !(a == b);
    public static bool operator <(SemVer? a, SemVer? b) => Compare(a, b) < 0;
    public static bool operator >(SemVer? a, SemVer? b) => Compare(a, b) > 0;
    public static bool operator <=(SemVer? a, SemVer? b) => Compare(a, b) <= 0;
    public static bool operator >=(SemVer? a, SemVer? b) => Compare(a, b) >= 0;

    static int Compare(SemVer? a, SemVer? b) => a is null ? (b is null ? 0 : -1) : a.CompareTo(b);

    [GeneratedRegex(@"(\d+)\.(\d+)\.(\d+)(?:-([0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?")]
    private static partial Regex Pattern();
}
