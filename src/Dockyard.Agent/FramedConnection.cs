using Dockyard.Engine;

namespace Dockyard.Agent;

// A connection from dockyard-host whose incoming side comes in UpstreamFrames: reading ends at the empty frame, while
// the connection itself stays open both ways.
sealed class FramedConnection(IConnection inner) : IConnection
{
    public Stream Stream { get; } = new FramedStream(inner.Stream);

    public void ShutdownSend() => inner.ShutdownSend();

    public void Dispose() => inner.Dispose();

    sealed class FramedStream(Stream inner) : Stream
    {
        readonly byte[] header = new byte[UpstreamFrames.HeaderSize];
        int left;
        bool ended;

        public override bool CanRead => true;
        public override bool CanWrite => inner.CanWrite;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) =>
            ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) =>
            ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            if (buffer.Length == 0) return 0;
            while (left == 0)
            {
                if (ended) return 0;
                if (await inner.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, ct) < header.Length)
                {
                    ended = true;
                    return 0;
                }
                left = UpstreamFrames.Length(header);
                ended = left == 0;
            }
            var n = await inner.ReadAsync(buffer[..Math.Min(buffer.Length, left)], ct);
            if (n == 0) throw new EndOfStreamException("the connection ended inside a frame");
            left -= n;
            return n;
        }

        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) => inner.WriteAsync(buffer, ct);
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken ct) => inner.WriteAsync(buffer, offset, count, ct);
        public override void Flush() => inner.Flush();
        public override Task FlushAsync(CancellationToken ct) => inner.FlushAsync(ct);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
