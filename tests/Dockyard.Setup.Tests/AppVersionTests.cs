using Dockyard.Core;
using Dockyard.Shared;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Setup")]
public sealed class AppVersionTests
{
    [Theory]
    [InlineData("0.13.0", "0.13.0")]
    [InlineData("0.13.0+5bd1c2e", "0.13.0")]
    [InlineData("0.14.0-beta.2+5bd1c2e9f0", "0.14.0-beta.2")]
    [InlineData(null, "0.0.0")]
    public void The_shown_version_is_the_informational_version_without_its_build_metadata(string? informational, string shown) =>
        Assert.Equal(shown, AppVersion.From(informational));

    [Theory]
    [InlineData("0.13.0+5bd1c2e")]
    [InlineData("0.14.0-beta.2+5bd1c2e9f0")]
    public void What_an_app_prints_for_version_is_what_setup_reads_back(string informational)
    {
        var printed = AppVersion.From(informational) + Environment.NewLine;
        Assert.Equal(AppVersion.From(informational), SemVer.Find(printed)?.ToString());
    }

    [Fact]
    public void Setup_s_own_version_follows_the_same_rule() =>
        Assert.Equal(AppVersion.Of(typeof(Paths).Assembly), Paths.AppVersion);
}
