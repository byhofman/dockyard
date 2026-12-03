namespace Dockyard.Agent;

// What was read to find the server name, then the rest of the connection, for the TLS that is spoken here after all.
sealed class ReplayStream(byte[] first, Stream rest) : Stream
{
    int offset;

    public override int Read(byte[] buffer, int index, int count) => Read(buffer.AsSpan(index, count));

    public override int Read(Span<byte> buffer)
    {
        if (offset < first.Length)
        {
            var n = Math.Min(buffer.Length, first.Length - offset);
            first.AsSpan(offset, n).CopyTo(buffer);
            offset += n;
            return n;
        }
        return rest.Read(buffer);
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        if (offset < first.Length) return Read(buffer.Span);
        return await rest.ReadAsync(buffer, ct);
    }

    public override Task<int> ReadAsync(byte[] buffer, int index, int count, CancellationToken ct) => ReadAsync(buffer.AsMemory(index, count), ct).AsTask();
    public override void Write(byte[] buffer, int index, int count) => rest.Write(buffer, index, count);
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) => rest.WriteAsync(buffer, ct);
    public override Task WriteAsync(byte[] buffer, int index, int count, CancellationToken ct) => rest.WriteAsync(buffer, index, count, ct);
    public override void Flush() => rest.Flush();
    public override Task FlushAsync(CancellationToken ct) => rest.FlushAsync(ct);
    public override bool CanRead => true;
    public override bool CanWrite => rest.CanWrite;
    public override bool CanSeek => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}
