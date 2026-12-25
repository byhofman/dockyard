using System.Net;
using System.Net.Sockets;
using System.Text;
using Dockyard.Core;
using Dockyard.Engine;
using Dockyard.Engine.Transport;
using Dockyard.Hosts;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Integration")]
[Trait("Component", "Https")]
public sealed class KeepCertificateTests
{
    // A stand-in agent that answers every request with reply(n), n counting from 0.
    sealed class FakeAgent : IDisposable
    {
        readonly TcpListener listener = new(IPAddress.Loopback, 0);
        readonly CancellationTokenSource stop = new();
        int asked;

        public FakeAgent(Func<int, string> reply)
        {
            listener.Start();
            _ = Task.Run(async () =>
            {
                while (!stop.IsCancellationRequested)
                {
                    using var client = await listener.AcceptTcpClientAsync(stop.Token);
                    var stream = client.GetStream();
                    await new StreamReader(stream).ReadLineAsync(stop.Token);
                    await stream.WriteAsync(Encoding.UTF8.GetBytes(reply(Interlocked.Increment(ref asked) - 1) + "\n"), stop.Token);
                }
            });
        }

        public int Asked => Volatile.Read(ref asked);
        public AgentClient Client => new(DockerEndpoint.Parse($"tcp://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}"));

        public void Dispose()
        {
            stop.Cancel();
            listener.Stop();
        }
    }

    static async Task<List<string>> Keep(FakeAgent agent, int requests)
    {
        List<string> lines = [];
        using var ct = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var settings = new Settings { DeclaredDomains = ["shop.test"] };
        var keeping = Https.KeepCertificateCurrent(agent.Client, new FakeHost(), () => settings, line => { lock (lines) lines.Add(line); },
            TimeSpan.FromMilliseconds(10), ct.Token);
        while (agent.Asked < requests && !ct.IsCancellationRequested) await Task.Delay(10);
        await ct.CancelAsync();
        try { await keeping; }
        catch (OperationCanceledException) { }
        lock (lines) return [.. lines];
    }

    [Fact]
    public async Task An_agent_that_refuses_is_reported_once_and_its_recovery_too()
    {
        using var agent = new FakeAgent(n => n < 5 ? """{"error":"unknown request"}""" : """{"domains":[]}""");

        var lines = await Keep(agent, 10);

        Assert.Equal(["Giving the engine its HTTPS certificate and domains: unknown request", "Giving the engine its HTTPS certificate and domains: works again"], lines);
    }

    sealed class KeysThatFailOnStop(CancellationTokenSource stop) : ICaKeyStore
    {
        public Task<string?> Read()
        {
            stop.Cancel();
            throw new IOException("the keychain went away");
        }

        public Task Write(string keyPem) => Task.CompletedTask;
        public Task Delete() => Task.CompletedTask;
    }

    // #420: setup's shutdown waits for the loop and expects it to end as stopped. A failure thrown while it is being stopped,
    // such as a refused connection when the engine went first, escaped instead.
    [Fact]
    public async Task A_failure_while_it_is_stopped_ends_it_as_stopped()
    {
        using var agent = new FakeAgent(_ => """{"domains":[]}""");
        using var ct = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var host = new FakeHost { Keys = new KeysThatFailOnStop(ct) };
        Directory.CreateDirectory(host.CaDirectory);
        try
        {
            await File.WriteAllTextAsync(LocalCa.CertificateFile(host.CaDirectory), "", TestContext.Current.CancellationToken);
            List<string> lines = [];
            var keeping = Https.KeepCertificateCurrent(agent.Client, host, () => new Settings { HttpsEnabled = true }, lines.Add, TimeSpan.FromMilliseconds(10), ct.Token);

            try { await keeping; }
            catch (OperationCanceledException) { }
            Assert.True(ct.IsCancellationRequested);
            Assert.Empty(lines);
        }
        finally { Directory.Delete(host.CaDirectory, recursive: true); }
    }

    [Fact]
    public async Task An_engine_that_is_not_there_is_waited_for_without_a_word()
    {
        var port = new TcpListener(IPAddress.Loopback, 0);
        port.Start();
        var closed = ((IPEndPoint)port.LocalEndpoint).Port;
        port.Stop();
        List<string> lines = [];
        using var ct = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        var agent = new AgentClient(DockerEndpoint.Parse($"tcp://127.0.0.1:{closed}"));

        try { await Https.KeepCertificateCurrent(agent, new FakeHost(), () => new Settings { DeclaredDomains = ["shop.test"] }, lines.Add, TimeSpan.FromMilliseconds(10), ct.Token); }
        catch (OperationCanceledException) { }

        Assert.Empty(lines);
    }
}
