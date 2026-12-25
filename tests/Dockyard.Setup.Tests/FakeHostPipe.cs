using Dockyard.Shared;

namespace Dockyard.Setup.Tests;

// dockyard-host on a pipe of the test's own. Up only once the test starts it, as after setup replaced it; it starts the
// engine in the fake distro when asked to attach or start, and stops it when asked to stop.
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
sealed class FakeHostPipe(FakeDistro distro) : IDisposable
{
    readonly CancellationTokenSource stop = new();
    public string Pipe { get; } = $"dockyard-host-test-{Guid.NewGuid():N}";
    public List<HostRequest> Asked { get; } = [];
    public int Launched { get; private set; }

    public async Task<bool> Launch(string? pipe)
    {
        Assert.Equal(Pipe, pipe);
        Launched++;
        if (HostPipe.Listens(Pipe)) return true;
        _ = HostPipe.Serve(Handle, stop.Token, Pipe);
        for (var i = 0; i < 100 && !HostPipe.Listens(Pipe); i++) await Task.Delay(20);
        return HostPipe.Listens(Pipe);
    }

    Task<string> Handle(HostRequest request)
    {
        lock (Asked) Asked.Add(request);
        switch (request)
        {
            case HostRequest.Attach or HostRequest.Start:
                distro.Booted = true;
                distro.DockerdRuns = true;
                return Task.FromResult(request == HostRequest.Attach ? HostPipe.Running : HostPipe.Ok);
            case HostRequest.Stop:
                distro.DockerdRuns = false;
                return Task.FromResult(HostPipe.Ok);
            default:
                return Task.FromResult(distro.DockerdRuns ? HostPipe.Running : HostPipe.Stopped);
        }
    }

    public void Dispose()
    {
        stop.Cancel();
        stop.Dispose();
    }
}
