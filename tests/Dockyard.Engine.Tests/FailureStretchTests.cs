namespace Dockyard.Engine.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Engine.Failures")]
public sealed class FailureStretchTests
{
    [Fact]
    public void A_stretch_of_one_failure_is_one_line_and_its_end_another()
    {
        List<string> lines = [];
        var failures = new FailureStretch(lines.Add, "Watching");

        failures.Recovered();
        for (var i = 0; i < 3; i++) failures.Failed(new IOException("socket gone"));
        Assert.True(failures.Failing);
        failures.Recovered();
        failures.Recovered();

        Assert.Equal(["Watching: socket gone", "Watching: works again"], lines);
        Assert.False(failures.Failing);
    }

    [Fact]
    public void Another_failure_within_a_stretch_is_written_too()
    {
        List<string> lines = [];
        var failures = new FailureStretch(lines.Add, "Watching");

        failures.Failed(new IOException("socket gone"));
        failures.Failed(new TimeoutException("too slow"));
        failures.Failed(new TimeoutException("too slow"));

        Assert.Equal(["Watching: socket gone", "Watching: too slow"], lines);
    }

    [Fact]
    public void A_failure_nobody_expects_is_written_with_its_trace()
    {
        List<string> lines = [];
        var failures = new FailureStretch(lines.Add, "Watching");

        try { throw new NullReferenceException("null here"); }
        catch (NullReferenceException e) { failures.Failed(e); }

        var line = Assert.Single(lines);
        Assert.StartsWith("Watching: System.NullReferenceException: null here", line);
        Assert.Contains(nameof(A_failure_nobody_expects_is_written_with_its_trace), line);
    }

    [Theory]
    [InlineData(typeof(IOException), true)]
    [InlineData(typeof(TimeoutException), true)]
    [InlineData(typeof(InvalidOperationException), true)]
    [InlineData(typeof(ArgumentException), true)]
    [InlineData(typeof(UnauthorizedAccessException), true)]
    [InlineData(typeof(HttpRequestException), true)]
    [InlineData(typeof(NullReferenceException), false)]
    [InlineData(typeof(KeyNotFoundException), false)]
    [InlineData(typeof(InvalidCastException), false)]
    [InlineData(typeof(ObjectDisposedException), false)]
    [InlineData(typeof(ArgumentNullException), false)]
    [InlineData(typeof(System.Text.Json.JsonException), false)]
    public void Known_failures_are_the_expected_kinds_and_not_bugs(Type type, bool known)
    {
        var e = type == typeof(ObjectDisposedException) ? new ObjectDisposedException("x") : (Exception)Activator.CreateInstance(type, "x")!;
        Assert.Equal(known, KnownFailures.IsKnown(e));
        Assert.Equal(known, KnownFailures.Plain(e) is not null);
    }

    public static TheoryData<Exception, string> Words => new()
    {
        { new HttpRequestException("An error occurred while sending the request.", new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.ConnectionRefused)), "Nothing answered: the connection was refused." },
        { new HttpRequestException("An error occurred while sending the request.", new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.HostNotFound)), "The name could not be found. Check the network connection." },
        { new HttpRequestException("The SSL connection could not be established, see inner exception.", new System.Security.Authentication.AuthenticationException("Authentication failed")), "The server could not be reached. Check the network connection." },
        { new HttpRequestException("github.com answered 503"), "github.com answered 503" },
        { new HttpRequestException("github.com is refusing or limiting requests from this network right now (403). Try again later.", null, System.Net.HttpStatusCode.Forbidden), "github.com is refusing or limiting requests from this network right now (403). Try again later." },
        { new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout of 100 seconds elapsing."), "It did not answer in time." },
        { new TimeoutException("The operation has timed out."), "It did not answer in time." },
        { new InvalidOperationException("Administrator approval was declined"), "Administrator approval was declined" },
        { new NotFoundException("No such container: web"), "No such container: web" },
    };

    [Theory]
    [MemberData(nameof(Words))]
    public void Known_failures_are_said_in_words(Exception e, string words) => Assert.Equal(words, KnownFailures.Plain(e));

    [Theory]
    [InlineData(5)]
    [InlineData(225)]
    public void A_program_Windows_blocks_is_named_with_the_command_that_allows_it(int code)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Defender and these error codes are Windows'");
        var e = new System.ComponentModel.Win32Exception(code, @"An error occurred trying to start process 'C:\it's\dockyard.exe' with working directory 'C:\'. Access is denied.");
        Assert.Contains(@"-AttackSurfaceReductionOnlyExclusions 'C:\it''s\dockyard.exe'", DefenderHelp.NotStarted(@"C:\it's\dockyard.exe"));
        Assert.StartsWith("Windows did not let ", KnownFailures.Plain(e));
    }

    [Fact]
    public void Image_layers_Defender_keeps_from_being_unpacked_say_how_to_allow_it()
    {
        var plain = KnownFailures.Plain(new DockerException(System.Net.HttpStatusCode.InternalServerError, @"hcsshim::ProcessBaseLayer \\?\C:\ProgramData\docker: Access is denied."))!;
        Assert.StartsWith("hcsshim::ProcessBaseLayer", plain);
        Assert.EndsWith(@"-ControlledFolderAccessAllowedApplications 'C:\Program Files\Docker\dockerd.exe'", plain);
    }

    static Exception StartFailure(string file)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file) { UseShellExecute = false })?.Dispose(); }
        catch (Exception e) { return e; }
        throw new InvalidOperationException($"{file} started");
    }

    [Fact]
    public void A_program_that_is_not_on_path_is_said_in_words()
    {
        var e = StartFailure("dockyard-no-such-tool");

        Assert.IsType<System.ComponentModel.Win32Exception>(e);
        Assert.Equal("dockyard-no-such-tool could not be started: it is not installed or not on PATH.", KnownFailures.Plain(e));
    }

    [Fact]
    public void A_program_whose_file_is_missing_names_the_file()
    {
        var file = Path.Combine(Path.GetTempPath(), $"dockyard-{Guid.NewGuid():N}", OperatingSystem.IsWindows() ? "docker.exe" : "docker");

        Assert.Equal($"docker could not be started: {file} does not exist.", KnownFailures.Plain(StartFailure(file)));
    }

    [Fact]
    public void Another_file_not_found_keeps_its_own_words()
    {
        var e = new System.ComponentModel.Win32Exception(2, "The system cannot find the file specified.");

        Assert.Equal("The system cannot find the file specified.", KnownFailures.Plain(e));
    }
}
