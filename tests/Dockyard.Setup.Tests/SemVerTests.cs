using Dockyard.Core;
using Dockyard.Hosts;
using Dockyard.Setup;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Updates")]
public sealed class SemVerTests
{
    [Theory]
    [InlineData("1.9.0", "1.10.0")]
    [InlineData("0.9.9", "0.10.0")]
    [InlineData("1.0.0-beta.2", "1.0.0-beta.10")]
    [InlineData("1.0.0-beta.10", "1.0.0")]
    [InlineData("1.0.0-alpha", "1.0.0-alpha.1")]
    [InlineData("1.0.0-alpha.1", "1.0.0-alpha.beta")]
    [InlineData("1.0.0-beta.11", "1.0.0-rc.1")]
    [InlineData("1.0.0", "1.0.1-beta.1")]
    public void Versions_order_as_semver_does(string older, string newer)
    {
        var a = SemVer.Find(older)!;
        var b = SemVer.Find(newer)!;

        Assert.True(a < b, $"{older} < {newer}");
        Assert.True(b > a, $"{newer} > {older}");
        Assert.NotEqual(a, b);
    }

    [Theory]
    [InlineData("1.0.0-beta.-1", "1.0.0-beta.1", false)]
    [InlineData("1.0.0-99999999999999999998", "1.0.0-99999999999999999999", false)]
    [InlineData("1.0.0-beta.01", "1.0.0-beta.1", true)]
    public void Only_digits_are_a_number_and_what_is_equal_hashes_alike(string a, string b, bool equal)
    {
        var (x, y) = (SemVer.Find(a)!, SemVer.Find(b)!);
        Assert.Equal(equal, x == y);
        if (equal) Assert.Equal(x.GetHashCode(), y.GetHashCode());
    }

    [Fact]
    public void A_number_too_large_to_hold_is_no_version() => Assert.Null(SemVer.Find("99999999999.0.0"));

    [Fact]
    public void Build_metadata_and_surrounding_text_play_no_part()
    {
        Assert.Equal(SemVer.Find("0.13.0-beta.1"), SemVer.Find("cli/v0.13.0-beta.1+510cea3"));
        Assert.Equal("0.13.0-beta.1", SemVer.Find("dockyard 0.13.0-beta.1+510cea3")!.ToString());
        Assert.Equal(new SemVer(1, 0, 0), new Version(1, 0, 0));
        Assert.Null(SemVer.Find("no version"));
    }

    [Fact]
    public void Another_tool_s_suffix_is_no_prerelease_but_one_of_Dockyard_s_own_is()
    {
        Assert.False(SemVer.FindPlain("29.9.2-1~ubuntu.24.04~noble")!.IsPrerelease);
        Assert.Equal("0.13.0-beta.1", SemVer.Find("0.13.0-beta.1+abc")!.ToString());
    }

    [Fact]
    public void A_prerelease_installed_is_updated_by_the_release_it_came_before()
    {
        var installed = SemVer.Find("0.13.0-beta.2");

        Assert.True(SemVer.Find("0.13.0") > installed);
        Assert.True(SemVer.Find("0.13.0-beta.3") > installed);
        Assert.False(SemVer.Find("0.12.9") > installed);
    }

    const string Index = """
        {
          "cli": { "version": "0.12.0", "tag": "cli/v0.12.0", "prerelease": { "version": "0.13.0-beta.2", "tag": "cli/v0.13.0-beta.2", "requires": { "dashboard": "0.13.0-beta.1" } } },
          "tray": { "version": "0.11.0", "tag": "tray/v0.11.0" },
          "dashboard": { "version": "0.13.0-beta.1", "tag": "dashboard/v0.13.0-beta.1" }
        }
        """;

    [Fact]
    public void Without_prereleases_the_index_gives_each_component_s_release()
    {
        var index = ComponentIndex.Parse(Index);

        Assert.Equal(("cli/v0.12.0", "0.12.0"), (index["cli"].Tag, index["cli"].Version.ToString()));
        Assert.Equal("tray/v0.11.0", index["tray"].Tag);
        // An index from before prereleases were kept apart can hold one as the entry; it is still a prerelease.
        Assert.False(index.ContainsKey("dashboard"));
    }

    [Fact]
    public void With_prereleases_the_index_gives_a_newer_prerelease_with_its_own_requirements()
    {
        var index = ComponentIndex.Parse(Index, includePrereleases: true);

        Assert.Equal(("cli/v0.13.0-beta.2", "0.13.0-beta.2"), (index["cli"].Tag, index["cli"].Version.ToString()));
        Assert.Equal("0.13.0-beta.1", index["cli"].Requires["dashboard"].ToString());
        Assert.Equal("tray/v0.11.0", index["tray"].Tag);
        Assert.Equal("dashboard/v0.13.0-beta.1", index["dashboard"].Tag);
    }

    [Fact]
    public void A_prerelease_older_than_the_release_is_not_offered()
    {
        var index = ComponentIndex.Parse("""
            { "cli": { "version": "0.13.0", "tag": "cli/v0.13.0", "prerelease": { "version": "0.13.0-rc.1", "tag": "cli/v0.13.0-rc.1" } } }
            """, includePrereleases: true);

        Assert.Equal("cli/v0.13.0", index["cli"].Tag);
    }

    [Fact]
    public async Task The_setting_is_off_by_default_and_saved_where_the_updates_read_it()
    {
        using var settings = new TempSettings();
        using var setup = Facade.For(new FakeHost(), settings);

        Assert.Equal(SettingDefinitions.Off, setup.GetSetting(SettingDefinitions.IncludePrereleases));
        await setup.SetSetting(SettingDefinitions.IncludePrereleases, SettingDefinitions.On, new Progress<SetupProgress>());
        Assert.Equal(SettingDefinitions.On, setup.GetSetting(SettingDefinitions.IncludePrereleases));
        Assert.True(Settings.Load(settings.File).IncludePrereleases);
        Assert.Contains(setup.SettingDefinitions, d => d is { Key: SettingDefinitions.IncludePrereleases, Kind: SettingKind.Toggle, Group: SettingDefinitions.ToolsGroup });
    }
}
