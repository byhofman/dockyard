using System.IO.Pipes;
using System.Net.Sockets;
using Dockyard.Shared;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Integration")]
[Trait("Component", "Pipes")]
public sealed class LocalPipeTests
{
    [Fact]
    public async Task A_line_the_handler_fails_on_is_written_down_and_the_next_one_is_served()
    {
        var name = $"dockyard-local-test-{Guid.NewGuid():N}";
        List<string> handled = [];
        List<string> logged = [];
        LocalPipe.Serve(name, line =>
        {
            if (line == "boom") throw new KeyNotFoundException("no such command");
            lock (handled) handled.Add(line);
        }, line => { lock (logged) logged.Add(line); });
        await Listening(name);

        Assert.True(LocalPipe.TrySend(name, "boom"));
        Assert.True(LocalPipe.TrySend(name, "show"));
        for (var i = 0; i < 250 && (Count(handled) == 0 || Count(logged) == 0); i++) await Task.Delay(20, TestContext.Current.CancellationToken);

        lock (handled) Assert.Equal(["show"], handled);
        lock (logged)
        {
            var line = Assert.Single(logged);
            Assert.StartsWith($"pipe {name}: 'boom' failed: System.Collections.Generic.KeyNotFoundException: no such command", line);
            Assert.Contains("   at ", line);
        }
    }

    // #296: a line sent right after another, or while the server is busy with one, is neither refused nor lost.
    [Fact]
    public async Task Every_line_sent_at_once_from_several_clients_arrives()
    {
        var name = $"dockyard-local-test-{Guid.NewGuid():N}";
        List<string> handled = [];
        LocalPipe.Serve(name, line => { lock (handled) handled.Add(line); }, _ => { });
        await Listening(name);

        const int clients = 6, lines = 40;
        var sent = await Task.WhenAll(Enumerable.Range(0, clients).Select(c => Task.Run(() =>
            Enumerable.Range(0, lines).Select(i => (Line: $"{c}-{i}", Sent: LocalPipe.TrySend(name, $"{c}-{i}", 5000))).ToList())));
        for (var i = 0; i < 500 && Count(handled) < clients * lines; i++) await Task.Delay(20, TestContext.Current.CancellationToken);

        var all = sent.SelectMany(s => s).ToList();
        Assert.Empty(all.Where(s => !s.Sent).Select(s => s.Line));
        lock (handled) Assert.Equal(all.Select(s => s.Line).Order(), handled.Order());
    }

    // A socket's path holds 104 bytes on macOS and 108 on Linux; this name alone is longer.
    [Fact]
    public async Task A_name_longer_than_a_socket_path_is_served()
    {
        var name = $"dockyard-local-test-{Guid.NewGuid():N}-{new string('x', 60)}";
        List<string> handled = [];
        LocalPipe.Serve(name, line => { lock (handled) handled.Add(line); }, _ => { });
        await Listening(name);

        Assert.True(LocalPipe.TrySend(name, "show"));
        for (var i = 0; i < 250 && Count(handled) == 0; i++) await Task.Delay(20, TestContext.Current.CancellationToken);

        lock (handled) Assert.Equal(["show"], handled);
    }

    // #420: Exists asks for the name itself. It is there while the only instance is busy with a client, looking leaves the
    // waiting instance to the next client, and it is gone with the last instance.
    [Fact]
    public void A_pipe_exists_exactly_while_an_instance_of_it_does()
    {
        if (!OperatingSystem.IsWindows()) return;
        var name = $"dockyard-local-test-{Guid.NewGuid():N}";
        Assert.False(LocalPipe.Exists(name));
        using (var server = new NamedPipeServerStream(name, PipeDirection.In, 1))
        {
            for (var i = 0; i < 100; i++) Assert.True(LocalPipe.Exists(name));
            using var client = new NamedPipeClientStream(".", name, PipeDirection.Out);
            client.Connect(0);
            server.WaitForConnection();
            Assert.True(LocalPipe.Exists(name));
        }
        Assert.False(LocalPipe.Exists(name));
    }

    // #444: a server killed hard leaves its socket file behind on Unix, and that file is not a dashboard that is open.
    [Fact]
    public void A_socket_file_nobody_listens_on_is_not_a_pipe()
    {
        if (OperatingSystem.IsWindows()) return;
        var dir = Directory.CreateTempSubdirectory("dockyard-pipe-");
        try
        {
            var path = Path.Combine(dir.FullName, "stale");
            var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            listener.Bind(new UnixDomainSocketEndPoint(path));
            listener.Listen();
            Assert.True(LocalPipe.Listens(path));

            // What kill -9 leaves: the file, with nothing behind it. Closing may unlink it, so it is taken aside first.
            var kept = path + ".kept";
            File.Move(path, kept);
            listener.Dispose();
            File.Move(kept, path);

            Assert.True(File.Exists(path));
            Assert.False(LocalPipe.Listens(path));
            Assert.False(LocalPipe.Listens(Path.Combine(dir.FullName, "missing")));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task A_served_pipe_exists_and_looking_costs_its_server_no_line()
    {
        if (OperatingSystem.IsWindows()) return;
        var name = $"dockyard-local-test-{Guid.NewGuid():N}";
        List<string> handled = [];
        LocalPipe.Serve(name, line => { lock (handled) handled.Add(line); }, _ => { });
        await Listening(name);

        for (var i = 0; i < 20; i++) Assert.True(LocalPipe.Exists(name));
        Assert.True(LocalPipe.TrySend(name, "show"));
        for (var i = 0; i < 250 && Count(handled) == 0; i++) await Task.Delay(20, TestContext.Current.CancellationToken);

        lock (handled) Assert.Equal(["show"], handled);
    }

    static async Task Listening(string name)
    {
        for (var i = 0; i < 250 && !LocalPipe.Exists(name); i++) await Task.Delay(20);
        Assert.True(LocalPipe.Exists(name));
    }

    static int Count(List<string> list)
    {
        lock (list) return list.Count;
    }
}
