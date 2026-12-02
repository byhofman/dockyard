using System.Reflection;
using Avalonia.Headless;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Features.Resources;
using Dockyard.Dashboard.Shell;
using Dockyard.Dashboard.Store;

namespace Dockyard.Dashboard.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Shell")]
[Trait("Component", "EngineMenu")]
public sealed class EngineGoneTests
{
    [Fact]
    public async Task Images_of_an_engine_that_went_away_or_was_switched_from_leave_the_list()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EngineGoneTests).Assembly);
        await session.Dispatch(() =>
        {
            var shell = TestShell.New();
            var images = (ImagesViewModel)shell.Sections.Single(s => s.Title == "Images").Content;
            void Show()
            {
                typeof(ImagesViewModel).GetField("all", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(images, new List<ImageRow> { new("sha256:" + new string('a', 64), "redis:7", 1000, DateTimeOffset.UnixEpoch, ["redis:7"], []) });
                images.ApplySearch("");
            }
            void Engine(string property, object value) =>
                typeof(EngineSession).GetProperty(property)!.SetValue(shell.Session, value);

            Show();
            Assert.Single(images.Rows);
            Engine(nameof(EngineSession.State), SessionState.Unavailable);
            Assert.Empty(images.Rows);

            Show();
            Engine(nameof(EngineSession.ContextName), "win");
            Assert.Empty(images.Rows);
        }, TestContext.Current.CancellationToken);
    }
}
