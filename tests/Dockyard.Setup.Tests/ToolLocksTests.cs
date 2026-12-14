using Dockyard.Core;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Tools")]
public sealed class ToolLocksTests
{
    const string Packages = @"C:\Program Files\WinGet\Packages";
    const string Links = @"C:\Program Files\WinGet\Links";

    [Fact]
    public void A_process_started_through_the_link_or_from_the_package_folder_holds_the_tool()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The paths and names are Windows'");
        var json = """
            [
              {"ProcessId":7564,"Name":"docker.exe","ExecutablePath":null,"CommandLine":"\"C:\\Program Files\\WinGet\\Links\\docker.exe\" --context linux exec x sh"},
              {"ProcessId":10,"Name":"docker.exe","ExecutablePath":"C:\\Program Files\\WinGet\\Packages\\Docker.DockerCLI_Microsoft.Winget.Source_8wekyb3d8bbwe\\docker\\docker.exe","CommandLine":"docker ps"},
              {"ProcessId":11,"Name":"docker.exe","ExecutablePath":"C:\\Program Files\\Docker\\Docker\\resources\\bin\\docker.exe","CommandLine":"docker ps"},
              {"ProcessId":12,"Name":"notepad.exe","ExecutablePath":"C:\\Windows\\notepad.exe","CommandLine":"notepad"},
              {"ProcessId":99,"Name":"docker.exe","ExecutablePath":null,"CommandLine":null}
            ]
            """;

        var found = ToolLocks.Match(json, [Tools.Docker], Packages, Links, self: 99);

        Assert.Equal([7564, 10], found.Select(p => p.Id));
    }

    [Fact]
    public void A_single_process_and_unreadable_output_are_handled()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The paths and names are Windows'");
        var one = """{"ProcessId":5,"Name":"helm.exe","ExecutablePath":null,"CommandLine":null}""";
        Assert.Equal([5], ToolLocks.Match(one, [Tools.Helm], Packages, Links, self: 1).Select(p => p.Id));
        Assert.Empty(ToolLocks.Match("not json", [Tools.Helm], Packages, Links, self: 1));
    }
}

[Trait("Kind", "Unit")]
[Trait("Component", "Tools")]
public sealed class SeenReleasesTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("dockyard-seen-tests").FullName;
    static readonly DateTime Day0 = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    public void Dispose() => Directory.Delete(dir, recursive: true);

    [Fact]
    public void A_release_is_offered_once_it_has_been_known_for_the_cooldown()
    {
        var version = new SemVer(1, 2, 3);

        Assert.Equal(Day0.AddDays(3), SeenReleases.ReadyOn(dir, "Kind", version, 3, Day0));
        Assert.Equal(Day0.AddDays(3), SeenReleases.ReadyOn(dir, "Kind", version, 3, Day0.AddDays(2)));
        Assert.Null(SeenReleases.ReadyOn(dir, "Kind", version, 3, Day0.AddDays(3)));
        Assert.Equal(Day0.AddDays(8), SeenReleases.ReadyOn(dir, "Kind", new SemVer(1, 2, 4), 3, Day0.AddDays(5)));
    }

    [Fact]
    public void Without_a_cooldown_everything_is_offered_and_nothing_is_written()
    {
        Assert.Null(SeenReleases.ReadyOn(dir, "Kind", new SemVer(1, 2, 3), 0, Day0));
        Assert.Empty(Directory.GetFiles(dir));
    }
}
