using Dockyard.Core;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Tools")]
[Trait("Component", "Updates")]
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
