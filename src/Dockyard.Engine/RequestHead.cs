using System.Runtime.InteropServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Dockyard.Engine;

// The first request on a connection to the engine, read before it is passed on: whether it comes from Dockyard's own
// apps, which poll and watch the engine without anyone using it, or from a docker command.
public static class RequestHead
{
    public const string UserAgent = "Dockyard";
    const int MaxHead = 64 * 1024;
    static ReadOnlySpan<byte> End => "\r\n\r\n"u8;

    // Up to and including the blank line after the headers, or what came before the client stopped sending. Byte by byte,
    // so nothing after it is read ahead.
    public static async Task<byte[]> Read(Stream stream, CancellationToken ct, int max = MaxHead)
    {
        var head = new List<byte>();
        var one = new byte[1];
        while (head.Count < max && await stream.ReadAsync(one, ct) == 1)
        {
            head.Add(one[0]);
            if (one[0] == '\n' && IsComplete(CollectionsMarshal.AsSpan(head))) break;
        }
        return [.. head];
    }

    public static bool IsComplete(ReadOnlySpan<byte> head) => head.EndsWith(End);

    public static bool FromDockyard(byte[] head)
    {
        foreach (var line in Encoding.Latin1.GetString(head).Split("\r\n"))
            if (line.StartsWith("user-agent:", StringComparison.OrdinalIgnoreCase))
                return line["user-agent:".Length..].Trim().StartsWith(UserAgent, StringComparison.Ordinal);
        return false;
    }

    // What Dockyard's apps get while the engine is stopped for being idle, instead of starting it.
    public static byte[] Stopped(string message)
    {
        var body = Encoding.UTF8.GetBytes($"{{\"message\":\"{JsonEncodedText.Encode(message, JavaScriptEncoder.UnsafeRelaxedJsonEscaping)}\"}}");
        var head = $"HTTP/1.1 503 Service Unavailable\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n";
        return [.. Encoding.ASCII.GetBytes(head), .. body];
    }
}
