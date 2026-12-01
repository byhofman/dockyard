using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Dockyard.Engine;

namespace Dockyard.Core;

readonly record struct DnsQuery(ushort Id, bool RecursionDesired, string Name, ushort Type, ushort Class, int End);

// The few DNS messages a server that only answers for its own zones needs: one question in, its answer, or why not.
static class DnsMessage
{
    public const int HeaderLength = 12;
    public const int UdpLimit = 512;
    public const ushort A = 1;
    public const ushort Soa = 6;
    public const ushort Aaaa = 28;
    public const ushort Any = 255;
    public const ushort In = 1;
    public const byte NoError = 0;
    public const byte ServerFailure = 2;
    public const byte NameError = 3;
    public const byte NotImplemented = 4;
    public const byte Refused = 5;
    public const uint Ttl = 5;

    // Every zone's server and mailbox are named under dockyard.internal, as in dockyard-dns's zone files, so no name
    // under a declared domain is made up for them.
    const string Server = DomainNames.Zone;

    // Null for anything that is not one standard query with one question, which gets no reply at all.
    public static DnsQuery? Parse(ReadOnlySpan<byte> packet)
    {
        if (packet.Length <= HeaderLength || (packet[2] & 0x80) != 0 || BinaryPrimitives.ReadUInt16BigEndian(packet[4..]) != 1) return null;
        var name = new StringBuilder();
        var i = HeaderLength;
        while (true)
        {
            if (i >= packet.Length) return null;
            int length = packet[i++];
            if (length == 0) break;
            // A question never needs a compression pointer, and a name is at most 255 bytes.
            if (length > 63 || i + length > packet.Length || name.Length + length > 253) return null;
            if (name.Length > 0) name.Append('.');
            name.Append(Encoding.ASCII.GetString(packet.Slice(i, length)).ToLowerInvariant());
            i += length;
        }
        if (i + 4 > packet.Length) return null;
        return new DnsQuery(BinaryPrimitives.ReadUInt16BigEndian(packet), (packet[2] & 0x01) != 0, name.ToString(),
            BinaryPrimitives.ReadUInt16BigEndian(packet[i..]), BinaryPrimitives.ReadUInt16BigEndian(packet[(i + 2)..]), i + 4);
    }

    public static bool IsStandardQuery(ReadOnlySpan<byte> packet) => ((packet[2] >> 3) & 0x0F) == 0;

    public static byte[] Answer(ReadOnlySpan<byte> query, DnsQuery question, IReadOnlyList<IPAddress> addresses)
    {
        using var reply = new MemoryStream();
        Head(reply, query, question, NoError, authoritative: true, answers: addresses.Count, authority: 0);
        foreach (var address in addresses)
        {
            var bytes = address.GetAddressBytes();
            // The question's name, by a pointer to it.
            Write16(reply, 0xC000 | HeaderLength);
            Write16(reply, address.AddressFamily == AddressFamily.InterNetworkV6 ? Aaaa : A);
            Write16(reply, In);
            Write32(reply, Ttl);
            Write16(reply, (ushort)bytes.Length);
            reply.Write(bytes);
        }
        return reply.ToArray();
    }

    // No such name, or no address of the kind asked for. The zone's SOA goes with it, so the client keeps that for no
    // longer than a name's own answer: a container that starts a moment later resolves at once.
    public static byte[] Negative(ReadOnlySpan<byte> query, DnsQuery question, byte rcode, string zone)
    {
        using var reply = new MemoryStream();
        Head(reply, query, question, rcode, authoritative: true, answers: 0, authority: 1);
        WriteName(reply, zone);
        Write16(reply, Soa);
        Write16(reply, In);
        Write32(reply, Ttl);
        using var data = new MemoryStream();
        WriteName(data, "ns." + Server);
        WriteName(data, "hostmaster." + Server);
        Write32(data, 1);
        Write32(data, 60);
        Write32(data, 60);
        Write32(data, 60);
        Write32(data, Ttl);
        Write16(reply, (ushort)data.Length);
        data.WriteTo(reply);
        return reply.ToArray();
    }

    public static byte[] Failure(ReadOnlySpan<byte> query, DnsQuery question, byte rcode)
    {
        using var reply = new MemoryStream();
        Head(reply, query, question, rcode, authoritative: false, answers: 0, authority: 0);
        return reply.ToArray();
    }

    // Over UDP a reply too long for a plain client is cut to its question with TC set, and the client asks again over TCP.
    public static byte[] ForUdp(byte[] reply, DnsQuery question)
    {
        if (reply.Length <= UdpLimit) return reply;
        var cut = reply[..question.End];
        cut[2] |= 0x02;
        cut.AsSpan(6, 6).Clear();
        return cut;
    }

    static void Head(MemoryStream reply, ReadOnlySpan<byte> query, DnsQuery question, byte rcode, bool authoritative, int answers, int authority)
    {
        Write16(reply, question.Id);
        // QR, the query's opcode, AA for Dockyard's own zones, the client's RD; no recursion is offered.
        reply.WriteByte((byte)(0x80 | (query[2] & 0x78) | (authoritative ? 0x04 : 0) | (question.RecursionDesired ? 0x01 : 0)));
        reply.WriteByte(rcode);
        Write16(reply, 1);
        Write16(reply, (ushort)answers);
        Write16(reply, (ushort)authority);
        Write16(reply, 0);
        reply.Write(query[HeaderLength..question.End]);
    }

    static void WriteName(Stream stream, string name)
    {
        foreach (var label in name.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            stream.WriteByte((byte)label.Length);
            stream.Write(Encoding.ASCII.GetBytes(label));
        }
        stream.WriteByte(0);
    }

    static void Write16(Stream stream, int value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, (ushort)value);
        stream.Write(bytes);
    }

    static void Write32(Stream stream, uint value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        stream.Write(bytes);
    }
}
