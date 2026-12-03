using Dockyard.Core;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "EngineConfig")]
public sealed class DaemonJsonTests
{
    const string Host = "npipe:////./pipe/docker_windows";

    [Fact]
    public void Names_the_user_so_access_works_without_signing_out()
    {
        Assert.Contains(@"""group"":""docker-users,PC\\ann""", DaemonJson.WithAccessFor(null, Host, @"PC\ann"));
    }

    [Fact]
    public void A_second_run_changes_nothing()
    {
        var once = DaemonJson.WithAccessFor(null, Host, @"PC\ann");
        Assert.Equal(once, DaemonJson.WithAccessFor(once, Host, @"PC\ANN"));
    }

    [Fact]
    public void Keeps_other_users_and_settings()
    {
        var config = DaemonJson.WithAccessFor("""{"group":"docker-users,PC\\bob","debug":true}""", Host, @"PC\ann");
        Assert.Contains(@"docker-users,PC\\bob,PC\\ann", config);
        Assert.Contains(@"""debug"":true", config);
    }

    [Fact]
    public void A_name_that_does_not_resolve_is_left_out()
    {
        Assert.Contains(@"""group"":""docker-users""", DaemonJson.WithAccessFor(null, Host, null));
    }

    [Fact]
    public void A_broken_file_is_reported_and_not_replaced()
    {
        var e = Assert.Throws<InvalidOperationException>(() => DaemonJson.WithAccessFor("""{ "registry-mirrors": ["https://mirror"], }x""", Host, null));
        Assert.Equal($"{DaemonJson.FilePath} is not valid JSON; it was left as it is", e.Message);
    }
}
