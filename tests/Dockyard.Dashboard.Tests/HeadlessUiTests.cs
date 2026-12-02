using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;

namespace Dockyard.Dashboard.Tests;

[Trait("Kind", "Unit")]
[Trait("Kind", "Architecture")]
[Trait("Component", "TestHarness")]
public sealed class HeadlessUiTests
{
    [Fact]
    public async Task Work_on_other_threads_never_takes_the_UI_thread_from_the_tests()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(HeadlessUiTests).Assembly);
        var uiThread = await session.Dispatch(() => Environment.CurrentManagedThreadId, TestContext.Current.CancellationToken);
        using var stop = new CancellationTokenSource();
        var elsewhere = 0;
        var background = new Thread(() =>
        {
            while (!stop.IsCancellationRequested)
                if (Dispatcher.UIThread.Thread.ManagedThreadId != uiThread) Interlocked.Increment(ref elsewhere);
        }) { IsBackground = true };
        background.Start();
        try
        {
            for (var i = 0; i < 50; i++)
                await session.Dispatch(() => new TextBlock { Text = "x" }.Measure(new(100, 100)), TestContext.Current.CancellationToken);
        }
        finally
        {
            stop.Cancel();
            background.Join();
        }
        Assert.Equal(0, elsewhere);
        Assert.Contains(typeof(HeadlessUiTests).Assembly.GetCustomAttributes(typeof(AssemblyFixtureAttribute), false),
            a => ((AssemblyFixtureAttribute)a).AssemblyFixtureType == typeof(TestApp.Started));
    }

    [Fact]
    public async Task An_async_test_body_is_waited_for_to_its_end()
    {
        var reached = false;
        await HeadlessUi.Run(async () =>
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
            reached = true;
        });
        Assert.True(reached);
        await Assert.ThrowsAsync<InvalidOperationException>(() => HeadlessUi.Run(async () =>
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
            throw new InvalidOperationException("after the first await");
        }));
    }

    [Fact]
    public void No_test_hands_an_async_body_to_the_headless_session_itself()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "Dockyard.slnx"))) root = Path.GetDirectoryName(root)!;
        var sep = Path.DirectorySeparatorChar;
        var direct = Directory.EnumerateFiles(Path.Combine(root, "tests"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{sep}obj{sep}") && !f.Contains($"{sep}bin{sep}") && Path.GetFileName(f) != "HeadlessUi.cs")
            .Where(f => Regex.IsMatch(File.ReadAllText(f), @"Dispatch\(\s*async\b|Func<Task>\s+\w+\)\s*=>\s*\w*\s*HeadlessUnitTestSession[^;]*\.Dispatch\("))
            .Select(Path.GetFileName).ToList();
        Assert.Empty(direct);
    }
}
