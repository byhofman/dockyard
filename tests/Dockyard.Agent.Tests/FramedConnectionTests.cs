using System.Text;
using Dockyard.Engine;

namespace Dockyard.Agent.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Agent.Wire")]
public sealed class FramedConnectionTests
{
    sealed class Bytes(byte[] incoming) : IConnection
    {
        public Stream Stream { get; } = new MemoryStream(incoming);
        public bool ShutDown { get; private set; }
        public void ShutdownSend() => ShutDown = true;
        public void Dispose() => Stream.Dispose();
    }

    static byte[] Frames(params string[] payloads) =>
        [.. payloads.SelectMany(p =>
        {
            var buffer = new byte[UpstreamFrames.HeaderSize + p.Length];
            Encoding.ASCII.GetBytes(p, buffer.AsSpan(UpstreamFrames.HeaderSize));
            return UpstreamFrames.Seal(buffer, p.Length).ToArray();
        })];

    [Fact]
    public async Task Reading_gives_the_payloads_and_ends_at_the_empty_frame()
    {
        var ct = TestContext.Current.CancellationToken;
        using var connection = new FramedConnection(new Bytes([.. Frames("GET /_ping", " HTTP/1.1"), .. UpstreamFrames.End, .. "not read"u8]));
        var read = new MemoryStream();

        await connection.Stream.CopyToAsync(read, 4, ct);

        Assert.Equal("GET /_ping HTTP/1.1", Encoding.ASCII.GetString(read.ToArray()));
        Assert.Equal(0, await connection.Stream.ReadAsync(new byte[8], ct));
    }

    [Fact]
    public async Task A_connection_that_ends_between_frames_ends_the_reading()
    {
        var ct = TestContext.Current.CancellationToken;
        using var connection = new FramedConnection(new Bytes(Frames("GET /_ping")));
        var read = new MemoryStream();

        await connection.Stream.CopyToAsync(read, ct);

        Assert.Equal("GET /_ping", Encoding.ASCII.GetString(read.ToArray()));
    }

    [Fact]
    public async Task A_connection_that_ends_inside_a_frame_is_an_error()
    {
        var ct = TestContext.Current.CancellationToken;
        using var connection = new FramedConnection(new Bytes(Frames("GET /_ping")[..8]));

        await Assert.ThrowsAsync<EndOfStreamException>(() => connection.Stream.CopyToAsync(Stream.Null, ct));
    }

    [Fact]
    public async Task A_frame_longer_than_any_sender_writes_is_refused()
    {
        var ct = TestContext.Current.CancellationToken;
        using var connection = new FramedConnection(new Bytes([0x7f, 0xff, 0xff, 0xff, 1, 2, 3]));

        await Assert.ThrowsAsync<IOException>(() => connection.Stream.CopyToAsync(Stream.Null, ct));
    }

    [Fact]
    public void Shutting_down_sends_on_the_connection_itself()
    {
        var inner = new Bytes([]);
        using var connection = new FramedConnection(inner);

        connection.ShutdownSend();

        Assert.True(inner.ShutDown);
    }
}
