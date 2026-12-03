using Dockyard.Dashboard.Common;

namespace Dockyard.Dashboard.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Failures")]
public sealed class FailureTests
{
    static void WithLog(Action<List<string>> test)
    {
        var folder = Directory.CreateTempSubdirectory("dockyard-failures-").FullName;
        var (log, show) = (Failures.LogFile, Failures.Show);
        try
        {
            Failures.LogFile = Path.Combine(folder, "dashboard-errors.log");
            var shown = new List<string>();
            Failures.Show = shown.Add;
            test(shown);
        }
        finally
        {
            (Failures.LogFile, Failures.Show) = (log, show);
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void A_command_that_throws_is_logged_and_shown_instead_of_ending_the_dashboard() => WithLog(shown =>
    {
        new Command(() => throw new InvalidOperationException("engine went away")).Execute(null);
        new Command<string>(_ => Task.FromException(new IOException("pipe broke"))).Execute("x");

        Assert.Equal(["engine went away", "pipe broke"], shown);
        var text = File.ReadAllText(Failures.LogFile);
        Assert.Contains("InvalidOperationException", text);
        Assert.Contains("pipe broke", text);
    });

    [Fact]
    public void A_bug_is_shown_in_words_that_point_at_the_log_and_never_as_its_own_text() => WithLog(shown =>
    {
        new Command(() => throw new NullReferenceException("Object reference not set to an instance of an object.")).Execute(null);

        Assert.Equal([$"Something went wrong inside Dockyard. The details are in {Failures.LogFile}."], shown);
        var text = File.ReadAllText(Failures.LogFile);
        Assert.Contains("System.NullReferenceException: Object reference not set", text);
        Assert.Contains("   at ", text);
    });

    [Fact]
    public Task A_dialog_s_failure_is_in_words_and_its_detail_in_the_log() => HeadlessUi.Run(async () =>
    {
        var folder = Directory.CreateTempSubdirectory("dockyard-failures-").FullName;
        var log = Failures.LogFile;
        try
        {
            Failures.LogFile = Path.Combine(folder, "dashboard-errors.log");
            var refused = new Dialog("Pull", "", "Pull", _ => throw new HttpRequestException("An error occurred while sending the request.",
                new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.ConnectionRefused)));
            var broken = new Dialog("Pull", "", "Pull", _ => throw new KeyNotFoundException("The given key 'x' was not present in the dictionary."));

            await refused.Confirm();
            await broken.Confirm();

            Assert.Equal("Nothing answered: the connection was refused.", refused.Error);
            Assert.Equal($"Something went wrong inside Dockyard. The details are in {Failures.LogFile}.", broken.Error);
            Assert.Contains("KeyNotFoundException", File.ReadAllText(Failures.LogFile));
        }
        finally
        {
            Failures.LogFile = log;
            Directory.Delete(folder, recursive: true);
        }
    });
}
