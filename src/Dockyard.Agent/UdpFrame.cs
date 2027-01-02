using System.Buffers.Binary;

namespace Dockyard.Agent;

// UDP datagrams over a stream: [length:2 big-endian][payload].
static class UdpFrame
{
    public const int MaxPayload = ushort.MaxValue;

    public static byte[] Encode(ReadOnlySpan<byte> payload)
    {
        if (payload.Length > MaxPayload) throw new ArgumentException("Datagram too large", nameof(payload));
        var frame = new byte[2 + payload.Length];
        BinaryPrimitives.WriteUInt16BigEndian(frame, (ushort)payload.Length);
        payload.CopyTo(frame.AsSpan(2));
        return frame;
    }

    public static async Task<byte[]?> ReadAsync(Stream stream, CancellationToken ct)
    {
        var header = new byte[2];
        if (await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, ct) < header.Length) return null;
        var payload = new byte[BinaryPrimitives.ReadUInt16BigEndian(header)];
        return await stream.ReadAtLeastAsync(payload, payload.Length, throwOnEndOfStream: false, ct) == payload.Length ? payload : null;
    }
}
