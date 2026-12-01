namespace Dockyard.Engine.Tests;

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
    }
}
