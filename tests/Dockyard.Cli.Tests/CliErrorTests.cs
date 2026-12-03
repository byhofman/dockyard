using System.Net.Sockets;
using Dockyard.Core;
using Dockyard.Engine;

namespace Dockyard.Cli.Tests;

// #286 for the CLI: what a failed command prints is plain words (ErrorLog.Explain); the exception goes to cli-errors.log.
[Trait("Kind", "Unit")]
[Trait("Component", "Cli")]
public sealed class CliErrorTests
{
    static readonly IReadOnlyList<ComponentInfo> Catalog =
    [
        new(Component.DockyardCli, "Dockyard CLI"),
        new(Component.Kind, "kind", Flag: "kind"),
    ];

    static CliHarness Failing(Exception failure)
    {
        var h = new CliHarness(Catalog);
        h.Host.Installed = true;
        h.Host.FailureOnSetComponent = failure;
        return h;
    }

    [Fact]
    public void A_bug_says_where_its_details_are_and_its_trace_goes_to_the_log()
    {
        using var h = Failing(new NullReferenceException());

        Assert.Equal(1, h.Run("component", "add", "kind"));

        Assert.Equal($"{KnownFailures.Unexpected}. The details are in {h.ErrorLogFile}.", h.Error.Trim());
        var log = File.ReadAllText(h.ErrorLogFile);
        Assert.Contains("dockyard component add (", log);
        Assert.Contains(nameof(NullReferenceException), log);
        Assert.Contains("   at ", log);
    }

    [Fact]
    public void The_arguments_of_a_failed_command_stay_out_of_the_log()
    {
        using var h = Failing(new NullReferenceException());

        h.Run("component", "add", "kind");

        Assert.DoesNotContain("dockyard component add kind", File.ReadAllText(h.ErrorLogFile));
    }

    [Fact]
    public void A_connection_that_was_refused_is_said_in_words()
    {
        using var h = Failing(new HttpRequestException("No connection could be made because the target machine actively refused it. (localhost:2375)",
            new SocketException((int)SocketError.ConnectionRefused)));

        Assert.Equal(1, h.Run("component", "add", "kind"));

        Assert.Equal("Nothing answered: the connection was refused.", h.Error.Trim());
        Assert.Contains("actively refused", File.ReadAllText(h.ErrorLogFile));
    }

    [Fact]
    public void Dockyards_own_failure_keeps_its_words()
    {
        using var h = Failing(new InvalidOperationException("kind could not be installed: the download was not complete"));

        Assert.Equal(1, h.Run("component", "add", "kind"));

        Assert.Equal("kind could not be installed: the download was not complete", h.Error.Trim());
    }

    [Fact]
    public void A_wrong_argument_is_still_exit_2_with_its_own_words_and_no_log()
    {
        using var h = new CliHarness(Catalog);

        Assert.Equal(2, h.Run("settings", "set", "no-such-setting", "1"));

        Assert.Contains("no-such-setting", h.Error);
        Assert.False(File.Exists(h.ErrorLogFile));
    }
}
