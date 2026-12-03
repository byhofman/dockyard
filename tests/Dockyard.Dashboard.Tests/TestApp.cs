using Avalonia;
using Avalonia.Headless;

[assembly: AvaloniaTestApplication(typeof(Dockyard.Dashboard.Tests.TestApp))]
[assembly: AvaloniaTestIsolation(AvaloniaTestIsolationLevel.PerAssembly)]
[assembly: AssemblyFixture(typeof(Dockyard.Dashboard.Tests.TestApp.Started))]

namespace Dockyard.Dashboard.Tests;

static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    // Avalonia's UI thread is whichever thread first asks Dispatcher.UIThread. Background work posts to it from any
    // thread, so the headless thread has to claim it before the first test runs and keep it to the end.
    public sealed class Started
    {
        public Started() => HeadlessUnitTestSession.GetOrStartForAssembly(typeof(TestApp).Assembly).Dispatch(() => { }, CancellationToken.None).GetAwaiter().GetResult();
    }
}
