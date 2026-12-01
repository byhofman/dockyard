using Avalonia.Headless;
using Dockyard.Dashboard.Shell;

namespace Dockyard.Dashboard.Tests;

public sealed class ActivityFooterTests
{
    [Fact]
    public async Task The_footer_shows_the_first_line_of_a_message_and_the_log_keeps_all_of_it()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ActivityFooterTests).Assembly);
        await session.Dispatch(() =>
        {
            var activity = new ActivityLog();
            activity.Note("contoso-web could not be removed:\nError response from daemon: conflict\nunable to remove", ActivityKind.Error);

            Assert.Equal("contoso-web could not be removed:", activity.Current);
            Assert.Contains("unable to remove", activity.Lines[^1].ToString());
        }, TestContext.Current.CancellationToken);
    }
}
