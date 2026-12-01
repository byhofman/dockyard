using System.Text.RegularExpressions;

namespace Dockyard.Dashboard.Tests;

public sealed class HeadlessUiTests
{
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
