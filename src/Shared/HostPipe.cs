using System.IO.Pipes;

namespace Dockyard.Shared;

// How Dockyard.Setup asks dockyard-host for something: a line with the request, a line with the answer, on a pipe only this
// user can open.
static class HostPipe
{
    public static string Name => $"dockyard-host-{Environment.UserName}";
    public const string Ok = "ok";
    public const string Running = "running";
    public const string Stopped = "stopped";
    const string ErrorPrefix = "error ";

    public static string Wire(HostRequest request) => request switch
    {
        HostRequest.Status => "status",
        HostRequest.Attach => "attach",
        HostRequest.Start => "start",
        HostRequest.Stop => "stop",
        HostRequest.DomainsOn => "domains on",
        HostRequest.DomainsOff => "domains off",
        HostRequest.Recovery => "recovery",
        _ => throw new ArgumentOutOfRangeException(nameof(request)),
    };

    public static HostRequest? Parse(string line) => Enum.GetValues<HostRequest>().Cast<HostRequest?>().FirstOrDefault(r => Wire(r!.Value) == line);

    public static string Error(string reason) => ErrorPrefix + reason;

    public static bool Listens(string? name = null) => LocalPipe.Exists(name ?? Name);

    // What went wrong, from an answer to a request that answers ok: null when it went well.
    public static string? Failure(string? answer) =>
        answer == Ok ? null : answer is null ? "dockyard-host did not answer" : answer.StartsWith(ErrorPrefix, StringComparison.Ordinal) ? answer[ErrorPrefix.Length..] : answer;

    // Null when no dockyard-host answered.
    public static async Task<string?> Ask(HostRequest request, TimeSpan timeout, string? name = null)
    {
        if (!LocalPipe.Present(name ?? Name)) return null;
        try
        {
            using var cts = new CancellationTokenSource(timeout);
            await using var pipe = new NamedPipeClientStream(".", LocalPipe.Address(name ?? Name), PipeDirection.InOut, LocalPipe.ClientOptions | PipeOptions.Asynchronous);
            await Connect(pipe, cts.Token);
            LocalPipe.CheckOwner(pipe);
            using var reader = new StreamReader(pipe);
            await using var writer = new StreamWriter(pipe) { AutoFlush = true };
            await writer.WriteLineAsync(Wire(request).AsMemory(), cts.Token);
            return await reader.ReadLineAsync(cts.Token);
        }
        catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException or UnauthorizedAccessException) { return null; }
    }

    // ConnectAsync blocks a thread-pool thread until an instance is free. Asks to a busy server in the same process, as in the
    // tests, then held every pool thread while the accept loops' next instances waited in the pool's queue, for seconds.
    static async Task Connect(NamedPipeClientStream pipe, CancellationToken ct)
    {
        while (true)
        {
            try
            {
                pipe.Connect(1);
                return;
            }
            catch (TimeoutException) { await Task.Delay(10, ct); }
        }
    }

    // Several accept loops, so asks at the same time do not queue behind one; each always has an instance waiting: the next
    // one is made before a connected one is handed off or a failed one is let go, because the name exists only while an
    // instance does, and Ask takes a missing name for no dockyard-host.
    public static Task Serve(Func<HostRequest, Task<string>> handle, CancellationToken ct, string? name = null) =>
        Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Accept(handle, ct, name ?? Name)));

    static async Task Accept(Func<HostRequest, Task<string>> handle, CancellationToken ct, string name)
    {
        var waiting = Listen(name);
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var pipe = waiting;
                // A client that leaves before its connection is taken fails only this instance; letting it escape would end
                // dockyard-host.
                try { await pipe.WaitForConnectionAsync(ct); }
                catch (IOException)
                {
                    waiting = Listen(name);
                    await pipe.DisposeAsync();
                    continue;
                }
                waiting = Listen(name);
                _ = Task.Run(async () =>
                {
                    await using (pipe)
                    {
                        try
                        {
                            using var reader = new StreamReader(pipe);
                            await using var writer = new StreamWriter(pipe) { AutoFlush = true };
                            if (await reader.ReadLineAsync(ct) is { } line)
                                await writer.WriteLineAsync(Parse(line.Trim()) is { } request ? await handle(request) : Error($"unknown request {line.Trim()}"));
                        }
                        catch (Exception e) when (e is IOException or OperationCanceledException) { }
                    }
                }, ct);
            }
        }
        finally { await waiting.DisposeAsync(); }
    }

    static NamedPipeServerStream Listen(string name) => new(LocalPipe.Address(name), PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
        PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
}
