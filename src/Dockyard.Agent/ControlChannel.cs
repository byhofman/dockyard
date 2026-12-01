using System.Text;
using System.Text.Json;
using Dockyard.Engine;

namespace Dockyard.Agent;

// The Mac's control connection: ports and memory out; clock, saver and stop in. What is sent goes to the newest connection.
sealed class ControlChannel(Action<string> log, Func<List<PublishedPort>> ports, ResourceSaver? saver, Action<long> setClock, Func<Task> stop)
{
    readonly object controlLock = new();
    StreamWriter? control;

    public async Task Serve(IConnection client, CancellationToken ct)
    {
        var writer = new StreamWriter(client.Stream, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
        lock (controlLock) control = writer;
        log("control connected");
        Send(new ControlMessage { Type = ControlTypes.Ports, Ports = ports() });

        using var reader = new StreamReader(client.Stream);
        try
        {
            while (await Lines.Read(reader, ct) is { } line)
            {
                var message = JsonSerializer.Deserialize(line, ControlJson.Default.ControlMessage);
                switch (message?.Type)
                {
                    case ControlTypes.Clock when message.UnixNs is { } ns:
                        setClock(ns);
                        break;
                    case ControlTypes.Saver when saver is not null:
                        saver.FreeAfter = message.FreeAfterSeconds is > 0 and var seconds ? TimeSpan.FromSeconds(seconds) : null;
                        break;
                    case ControlTypes.Stop:
                        await stop();
                        return;
                }
            }
        }
        finally
        {
            lock (controlLock) if (control == writer) control = null;
            log("control disconnected");
        }
    }

    public void Send(ControlMessage message)
    {
        var line = JsonSerializer.Serialize(message, ControlJson.Default.ControlMessage);
        lock (controlLock)
        {
            try { control?.WriteLine(line); }
            catch (Exception e) when (e is IOException or ObjectDisposedException) { control = null; }
        }
    }
}
