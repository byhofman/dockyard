using System.Diagnostics;
using Dockyard.Hosts;

namespace Dockyard.Setup.Tests;

// The os-release files are copied from each distribution's own container image.
[Trait("Kind", "Unit")]
[Trait("Kind", "Integration")]
[Trait("Component", "Hosts.Linux")]
public sealed class OsReleaseTests
{
    static string Root()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "Dockyard.slnx"))) root = Path.GetDirectoryName(root)!;
        return root;
    }

    static string Sample(string name) => Path.Combine(Root(), "tests", "Dockyard.Setup.Tests", "os-release", name);

    public static TheoryData<string, string?> Distributions => new()
    {
        { "ubuntu-24.04", "apt" },
        { "debian-13", "apt" },
        { "kali-rolling", "apt" },
        { "fedora-41", "dnf" },
        { "centos-stream-9", "dnf" },
        { "rocky-9", "dnf" },
        { "almalinux-9", "dnf" },
        { "oraclelinux-9", "dnf" },
        { "amazonlinux-2023", "dnf" },
        { "archlinux", "pacman" },
        { "manjaro", "pacman" },
        { "opensuse-tumbleweed", "zypper" },
        { "opensuse-leap-15.6", "zypper" },
        { "sles-15.6", "zypper" },
        { "alpine-3.22", null },
    };

    [Theory]
    [MemberData(nameof(Distributions))]
    public void Each_distribution_gets_its_package_manager(string sample, string? family)
    {
        var os = OsRelease.Parse(File.ReadAllText(Sample(sample)));

        Assert.Equal(family, os.Family);
        Assert.Equal(family is "apt" or "dnf", os.HasPackages);
        Assert.Equal(os.HasPackages ? family : null, os.PackageManager);
    }

    [Fact]
    public void Every_sample_is_in_the_table()
    {
        var files = Directory.GetFiles(Path.Combine(Root(), "tests", "Dockyard.Setup.Tests", "os-release")).Select(Path.GetFileName).Order();
        Assert.Equal(files, Distributions.Select(row => (string)row.Data.Item1).Order());
    }

    [Theory]
    [InlineData("ID=opensuse-microos\nID_LIKE=\"suse opensuse opensuse-tumbleweed microos\"\n", "zypper")]
    [InlineData("ID=custom\nID_LIKE=\"opensuse-tumbleweed\"\n", "zypper")]
    [InlineData("ID=arch\nID_LIKE=\"debian\"\n", "pacman")]
    [InlineData("ID=nixos\n", null)]
    [InlineData("", null)]
    public void The_first_id_that_names_a_family_wins(string text, string? family) =>
        Assert.Equal(family, OsRelease.Parse(text).Family);

    // setup-linux.sh works out the family itself, as root, before Dockyard's own code is there to ask.
    [Theory]
    [MemberData(nameof(Distributions))]
    public async Task The_setup_script_maps_each_distribution_the_same_way(string sample, string? family)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "setup-linux.sh runs on Linux");
        var script = File.ReadAllText(Path.Combine(Root(), "src", "Dockyard.Setup", "Hosts", "setup-linux.sh"));
        var start = script.IndexOf("family=\"\"\n", StringComparison.Ordinal);
        var block = script[start..(script.IndexOf("\ndone\n", start, StringComparison.Ordinal) + "\ndone\n".Length)];

        var run = new ProcessStartInfo("sh", ["-c", ". \"$1\"\n" + block + "printf %s \"$family\"", "sh", Sample(sample)])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var process = Process.Start(run)!;
        var output = await process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);

        Assert.True(process.ExitCode == 0, await process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken));
        Assert.Equal(family ?? "", output);
        Assert.Equal(OsRelease.Parse(File.ReadAllText(Sample(sample))).Family ?? "", output);
    }
}
