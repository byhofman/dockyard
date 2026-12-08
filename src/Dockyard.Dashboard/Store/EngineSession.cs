using Dockyard.Dashboard.Common;
using Dockyard.Engine;
using Dockyard.Hosts;

namespace Dockyard.Dashboard.Store;

sealed class EngineSession : Observable
{
    static readonly string[] EventTypes = ["container", "image", "volume", "network"];

    readonly HashSet<string> pending = [];
    readonly FailureStretch failures = new(Failures.Write, "Engine connection");
    CancellationTokenSource? cts;
    DockerClient? client;
    SessionState state = SessionState.Connecting;
    string? error;
    string contextName = "";
    bool flushScheduled;

    public ContainerStore Containers { get; } = new();
    public DockerClient? Client => client;
    public bool IsWindowsEngine => client?.IsWindows == true;

    public SessionState State
    {
        get => state;
        private set { if (Set(ref state, value)) Raise(nameof(IsConnected), nameof(IsUnavailable), nameof(IsReconnecting)); }
    }

    public bool IsConnected => State == SessionState.Connected;
    public bool IsUnavailable => State == SessionState.Unavailable;
    public bool IsReconnecting => State == SessionState.Reconnecting;
    public string? Error { get => error; private set => Set(ref error, value); }

    public string ContextName
    {
        get => contextName;
        private set { if (Set(ref contextName, value)) Raise(nameof(Engine), nameof(CliContext)); }
    }

    // What the docker CLI, kind and kubectl run with, so they reach the engine shown here.
    public string CliContext => DockerContext.ForCli(ContextName);

    // Which of Dockyard's engines the context reaches; null for any other engine.
    public EngineId? Engine => EngineIds.ForContext(ContextName);

    public event Action? Connected;
    public event Action<RouteAction>? ResourceChanged;

    public void Start()
    {
        Stop();
        cts = new CancellationTokenSource();
        _ = Run(cts.Token);
    }

    public void Stop()
    {
        cts?.Cancel();
        cts?.Dispose();
        cts = null;
    }

    // The engine is being stopped on purpose: it is gone, not a connection to win back, and what it reports while it stops
    // is not followed. Start follows it again.
    public void Halt()
    {
        Stop();
        Error = null;
        Containers.Clear();
        State = SessionState.Unavailable;
    }

    async Task Run(CancellationToken ct)
    {
        TimeSpan? delay = null;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var context = DockerContext.Resolve();
                ContextName = context.Name;
                if (client is null || client.Endpoint != context.Endpoint)
                {
                    client?.Dispose();
                    client = new DockerClient(context.Endpoint);
                    Containers.Clear();
                }

                await client.PingAsync(ct);
                var since = DateTimeOffset.UtcNow.AddSeconds(-1);
                Containers.Reset(await client.ListContainersAsync(all: true, ct));
                State = SessionState.Connected;
                Error = null;
                failures.Recovered();
                delay = null;
                Connected?.Invoke();

                await foreach (var e in client.EventsAsync(EventTypes, since, ct)) Handle(e);
                State = SessionState.Reconnecting;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                failures.Failed(ex);
                // An endpoint Dockyard cannot use is named by DockerEndpoint in words.
                Error = ex is FormatException ? ex.Message : Failures.Text(ex);
                if (ex is EngineUnavailableException or DockerContextException or FormatException)
                {
                    State = SessionState.Unavailable;
                    Containers.Clear();
                }
                else State = SessionState.Reconnecting;
            }

            delay = Backoff.Next(delay);
            try { await Task.Delay(delay.Value, ct); }
            catch (OperationCanceledException) { return; }
        }
    }

    void Handle(DockerEvent e)
    {
        var route = EventRouter.Route(e);
        switch (route.Kind)
        {
            case RouteKind.Refresh:
                pending.Add(route.Id);
                _ = FlushSoon();
                break;
            case RouteKind.Remove:
                pending.Remove(route.Id);
                Containers.Remove(route.Id);
                break;
            case RouteKind.None:
                break;
            default:
                ResourceChanged?.Invoke(route);
                break;
        }
    }

    async Task FlushSoon()
    {
        if (flushScheduled) return;
        flushScheduled = true;
        await Task.Delay(100);
        flushScheduled = false;

        var ids = pending.ToList();
        pending.Clear();
        if (client is not { } c) return;
        var missed = false;
        foreach (var id in ids)
        {
            try
            {
                var summary = await c.FindContainerAsync(id);
                if (c != client) return;
                if (summary is not null) Containers.Upsert(summary);
                else Containers.Remove(id);
            }
            catch (Exception) when (c != client || State != SessionState.Connected)
            {
                return;
            }
            catch (DockerException)
            {
            }
            catch (Exception e) when (e is HttpRequestException or IOException or TimeoutException or OperationCanceledException)
            {
                missed = true;
            }
        }
        // One that could not be read keeps its old state while the event stream goes on: the whole list is read again.
        if (missed)
            try
            {
                var all = await c.ListContainersAsync(all: true);
                if (c == client) Containers.Reset(all);
            }
            catch (Exception e) when (e is DockerException or HttpRequestException or IOException or TimeoutException or OperationCanceledException) { }
    }
}
