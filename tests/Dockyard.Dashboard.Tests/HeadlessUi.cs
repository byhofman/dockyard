using Avalonia.Headless;

namespace Dockyard.Dashboard.Tests;

// Runs an async test body on the headless UI thread and waits for all of it. HeadlessUnitTestSession has no Dispatch for
// a Func<Task>: one binds to Dispatch<Task>(Func<Task>), which hands back the body's task unawaited, so the test ended at
// the body's first await and whatever came after it, asserts included, never counted.
static class HeadlessUi
{
    public static Task Run(Func<Task> test) =>
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(HeadlessUi).Assembly).Dispatch(async () =>
        {
            await test();
            return true;
        }, TestContext.Current.CancellationToken);
}
