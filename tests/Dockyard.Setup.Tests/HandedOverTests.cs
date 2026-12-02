namespace Dockyard.Setup.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Setup")]
public sealed class HandedOverTests : IDisposable
{
    readonly string folder = Directory.CreateTempSubdirectory("dockyard-handed-over-").FullName;
    readonly string dashboard;
    readonly List<string> opened = [];

    public HandedOverTests()
    {
        dashboard = Path.Combine(folder, "dockyard-dashboard");
        File.WriteAllText(dashboard, "");
    }

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public void A_finished_step_opens_the_app_again_which_finds_the_result_once()
    {
        Assert.Equal(0, HandedOver.Finish(0, null, dashboard, "Updated Dashboard", folder, opened.Add));

        Assert.Equal([dashboard], opened);
        var result = HandedOver.Take(folder);
        Assert.True(result!.Ok);
        Assert.Equal("Updated Dashboard", result.Message);
        Assert.Null(HandedOver.Take(folder));
    }

    [Fact]
    public void A_failed_step_leaves_its_error_and_keeps_its_exit_code()
    {
        Assert.Equal(DockyardSetup.Failed, HandedOver.Finish(DockyardSetup.Failed, "The download failed", dashboard, "Updated Dashboard", folder, opened.Add));
        Assert.Equal(new { Ok = false, Message = "The download failed" }, HandedOver.Take(folder) is { } r ? new { r.Ok, r.Message } : null);

        HandedOver.Finish(7, null, dashboard, "Updated Dashboard", folder, opened.Add);
        Assert.Equal("It did not finish (exit code 7)", HandedOver.Take(folder)!.Message);
    }

    [Fact]
    public void A_run_nobody_handed_over_leaves_nothing_and_opens_nothing()
    {
        HandedOver.Finish(0, null, null, null, folder, opened.Add);
        Assert.Empty(opened);
        Assert.Null(HandedOver.Take(folder));
    }

    [Fact]
    public void An_app_that_is_no_longer_there_is_not_opened()
    {
        File.Delete(dashboard);
        HandedOver.Finish(0, null, dashboard, "Updated Dashboard", folder, opened.Add);
        Assert.Empty(opened);
    }

    [Fact]
    public void A_result_from_long_ago_is_removed_without_showing()
    {
        File.WriteAllText(Path.Combine(folder, "handed-over.json"), $$"""{"ok":true,"message":"Updated Dashboard","at":"{{DateTimeOffset.UtcNow.AddHours(-2):O}}"}""");
        Assert.Null(HandedOver.Take(folder));
        Assert.False(File.Exists(Path.Combine(folder, "handed-over.json")));
    }
}
