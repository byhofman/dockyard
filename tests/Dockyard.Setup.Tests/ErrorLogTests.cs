using System.ComponentModel;
using System.Diagnostics;
using Dockyard.Core;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Failures")]
public sealed class ErrorLogTests : IDisposable
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "dockyard-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
    }

    [Fact]
    public void A_program_that_cannot_start_is_said_in_words_and_dotnets_text_goes_to_the_log()
    {
        Win32Exception failure;
        try { Process.Start(new ProcessStartInfo("dockyard-no-such-docker") { UseShellExecute = false })?.Dispose(); throw new InvalidOperationException("it started"); }
        catch (Win32Exception e) { failure = e; }
        var log = new ErrorLog(Path.Combine(dir, "test-errors.log"));

        var shown = log.Explain(failure, "Images");

        Assert.Equal("dockyard-no-such-docker could not be started: it is not installed or not on PATH.", shown);
        Assert.Contains("An error occurred trying to start process 'dockyard-no-such-docker'", File.ReadAllText(log.File));
    }
}
