using System.Buffers.Binary;

namespace Dockyard.Engine;

// What dockyard-host passes from Windows to the WSL agent, in frames whose last is empty, so that a client done sending is
// told without a half-close. Windows ends a half-closed TCP connection that has received nothing for 120 seconds
// (FIN_WAIT_2), and with it whatever docker run, attach or exec had still to print (#399).
public static class UpstreamFrames
{
    public const string Mark = "framed";
    // The agent's answer to a framed header; an agent from before frames closes the connection instead.
    public const byte Accepted = (byte)'+';
    public const int HeaderSize = 4;
    public const int MaxPayload = 64 * 1024;

    // buffer holds the payload from HeaderSize on; the frame is buffer[..(HeaderSize + length)].
    public static Memory<byte> Seal(Memory<byte> buffer, int length)
    {
        BinaryPrimitives.WriteInt32BigEndian(buffer.Span, length);
        return buffer[..(HeaderSize + length)];
    }

    public static byte[] End => new byte[HeaderSize];

    // The payload's length, or 0 at the end; throws on a length no sender writes.
    public static int Length(ReadOnlySpan<byte> header)
    {
        var length = BinaryPrimitives.ReadInt32BigEndian(header);
        return length is >= 0 and <= MaxPayload ? length : throw new IOException($"a frame of {length} bytes");
    }
}
