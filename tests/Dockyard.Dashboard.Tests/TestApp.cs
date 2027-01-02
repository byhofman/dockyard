using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;

[assembly: AvaloniaTestApplication(typeof(Dockyard.Dashboard.Tests.TestApp))]
[assembly: AvaloniaTestIsolation(AvaloniaTestIsolationLevel.PerAssembly)]
[assembly: AssemblyFixture(typeof(Dockyard.Dashboard.Tests.TestApp.Started))]

namespace Dockyard.Dashboard.Tests;

static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    // Avalonia's UI thread is whichever thread first asks Dispatcher.UIThread. Background work posts to it from any
    // thread, so the headless thread has to claim it before the first test runs and keep it to the end. An icon belongs to
    // the thread that first asks for it, so that thread loads them all: a shell made outside it would take its sections'.
    public sealed class Started
    {
        public Started() => HeadlessUnitTestSession.GetOrStartForAssembly(typeof(TestApp).Assembly).Dispatch(() =>
        {
            foreach (var key in Application.Current!.Resources.Keys.ToList()) Application.Current.TryGetResource(key, null, out _);
        }, CancellationToken.None).GetAwaiter().GetResult();
    }
}
