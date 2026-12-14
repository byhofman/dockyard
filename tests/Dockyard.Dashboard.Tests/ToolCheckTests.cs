using Dockyard.Dashboard.Common;

namespace Dockyard.Dashboard.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Tools")]
public sealed class ToolCheckTests
{
    [Fact]
    public async Task Showing_a_section_reuses_a_recent_answer_and_a_change_in_Tools_asks_again()
    {
        List<string> asked = [];
        var tools = new ToolCheck(args => { lock (asked) asked.Add(string.Join(' ', args)); return Task.FromResult(args[0] != "buildx"); }, TimeSpan.Zero);

        await tools.Current(TimeSpan.FromMinutes(1));
        await tools.Current(TimeSpan.FromMinutes(1));
        await tools.Current();
        Assert.Equal(["--version", "buildx version", "compose version"], asked.Order());
        Assert.False(tools.HasBuildx);

        await tools.Refresh();
        Assert.Equal(6, asked.Count);
        await tools.Current(TimeSpan.Zero);
        Assert.Equal(9, asked.Count);
    }

    [Fact]
    public async Task Docker_that_fails_once_while_an_update_replaces_it_is_not_reported_missing()
    {
        var calls = 0;
        var tools = new ToolCheck(args => Task.FromResult(args[0] != "--version" || ++calls > 1), TimeSpan.Zero);
        await tools.Refresh();
        Assert.True(tools.HasDocker);
        Assert.False(tools.HasHint);

        var gone = new ToolCheck(_ => Task.FromResult(false), TimeSpan.Zero);
        await gone.Refresh();
        Assert.False(gone.HasDocker);
    }
}
