using System.Buffers.Binary;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace Dockyard.Core;

interface IPublicDns
{
    // Whether DNS outside Dockyard has a zone at exactly this name: an SOA or NS record of its own. Null when nobody answered.
    Task<bool?> HasZone(string domain, CancellationToken ct);
}

// Asks the DNS servers this computer uses, then two public ones, before the domain is routed to Dockyard. .NET has no
// lookup for SOA or NS, so the query is put together here.
sealed class PublicDns : IPublicDns
{
    public const ushort Soa = 6;
    public const ushort Ns = 2;
    static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);
    static readonly IPAddress[] Fallback = [IPAddress.Parse("1.1.1.1"), IPAddress.Parse("8.8.8.8")];

    public async Task<bool?> HasZone(string domain, CancellationToken ct)
    {
        foreach (var server in Servers())
        {
            bool? found = null;
            foreach (var type in new[] { Soa, Ns })
            {
                if (await Ask(server, Query(domain, type), ct) is not { } reply || Records(reply, domain, type) is not { } count) { found = null; break; }
                found = (found ?? false) || count > 0;
            }
            if (found is { } answer) return answer;
        }
        return null;
    }

    static IEnumerable<IPAddress> Servers()
    {
        List<IPAddress> own = [];
        try
        {
            own = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up)
                .SelectMany(n => n.GetIPProperties().DnsAddresses)
                .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(DomainRelay.Address))
                .ToList();
        }
        catch (Exception e) when (e is NetworkInformationException or PlatformNotSupportedException) { }
        return own.Concat(Fallback).Distinct();
    }

    static async Task<byte[]?> Ask(IPAddress server, byte[] query, CancellationToken ct)
    {
        try
        {
            using var socket = new Socket(server.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(Timeout);
            await socket.ConnectAsync(server, 53, timeout.Token);
            await socket.SendAsync(query, timeout.Token);
            var buffer = new byte[4096];
            var n = await socket.ReceiveAsync(buffer, timeout.Token);
            return buffer[..n];
        }
        catch (Exception e) when (e is SocketException || e is OperationCanceledException && !ct.IsCancellationRequested) { return null; }
    }

    public static byte[] Query(string domain, ushort type)
    {
        var packet = new List<byte>();
        var id = (ushort)Random.Shared.Next(ushort.MaxValue);
        packet.AddRange([(byte)(id >> 8), (byte)id, 0x01, 0x00, 0, 1, 0, 0, 0, 0, 0, 0]);
        foreach (var label in domain.Split('.'))
        {
            packet.Add((byte)label.Length);
            packet.AddRange(Encoding.ASCII.GetBytes(label));
        }
        packet.AddRange([0, (byte)(type >> 8), (byte)type, 0, 1]);
        return [.. packet];
    }

    // How many records of this type the answer holds for exactly this name, or null for a reply that says nothing: a server
    // failure, a refusal or a packet that does not parse. NXDOMAIN is an answer: there is none.
    public static int? Records(byte[] reply, string domain, ushort type)
    {
        try
        {
            if (reply.Length < 12 || (reply[2] & 0x80) == 0) return null;
            var rcode = reply[3] & 0x0F;
            if (rcode == 3) return 0;
            if (rcode != 0) return null;
            var questions = BinaryPrimitives.ReadUInt16BigEndian(reply.AsSpan(4));
            var answers = BinaryPrimitives.ReadUInt16BigEndian(reply.AsSpan(6));
            var offset = 12;
            for (var i = 0; i < questions; i++)
            {
                ReadName(reply, ref offset);
                offset += 4;
            }
            var count = 0;
            for (var i = 0; i < answers; i++)
            {
                var name = ReadName(reply, ref offset);
                var recordType = BinaryPrimitives.ReadUInt16BigEndian(reply.AsSpan(offset));
                var length = BinaryPrimitives.ReadUInt16BigEndian(reply.AsSpan(offset + 8));
                offset += 10 + length;
                if (offset > reply.Length) return null;
                if (recordType == type && string.Equals(name, domain, StringComparison.OrdinalIgnoreCase)) count++;
            }
            return count;
        }
        catch (ArgumentException) { return null; }
        catch (IndexOutOfRangeException) { return null; }
        catch (InvalidDataException) { return null; }
    }

    static string ReadName(byte[] packet, ref int offset)
    {
        var labels = new List<string>();
        var position = offset;
        var jumped = false;
        for (var hops = 0; ; hops++)
        {
            if (hops > 127) throw new InvalidDataException("A name that points in a circle");
            var length = packet[position];
            if (length == 0)
            {
                if (!jumped) offset = position + 1;
                break;
            }
            if ((length & 0xC0) == 0xC0)
            {
                if (!jumped) offset = position + 2;
                position = ((length & 0x3F) << 8) | packet[position + 1];
                jumped = true;
                continue;
            }
            labels.Add(Encoding.ASCII.GetString(packet, position + 1, length));
            position += length + 1;
        }
        return string.Join('.', labels);
    }
}
