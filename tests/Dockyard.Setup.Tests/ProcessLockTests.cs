namespace Dockyard.Setup.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "BackgroundDuties")]
[Trait("Component", "TrayInstance")]
public sealed class ProcessLockTests
{
    [Fact]
    public void A_lock_is_held_by_one_taker_until_it_is_let_go_and_the_tray_is_found_by_it()
    {
        var file = Path.Combine(Path.GetTempPath(), "dockyard-tests-" + Guid.NewGuid().ToString("N") + ".lock");
        Assert.False(ProcessLock.IsHeld(file));

        using (var first = ProcessLock.TryTake(file))
        {
            Assert.NotNull(first);
            Assert.True(ProcessLock.IsHeld(file));
            Assert.Null(ProcessLock.TryTake(file));
        }

        Assert.False(ProcessLock.IsHeld(file));
        using (var again = ProcessLock.TryTake(file)) Assert.NotNull(again);
        File.Delete(file);
    }
}
