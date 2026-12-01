using Dockyard.Engine;

namespace Dockyard.Agent;

sealed class DockerClusterEngine(Func<DockerClient> connect, Action<string> log) : IClusterEngine
{
    public async Task<IReadOnlyList<ContainerSummary>> List(CancellationToken ct)
    {
        using var docker = connect();
        return await docker.ListContainersAsync(all: true, ct);
    }

    public async Task Run(ServiceContainerSpec spec, CancellationToken ct)
    {
        using var docker = connect();
        await Services.EnsureImage(docker, spec.Image, log, ct);
        var id = (await docker.PostNodeAsync($"containers/create?name={Uri.EscapeDataString(spec.Name)}", spec.CreateBody(), ct))!["Id"]!.GetValue<string>();
        try { await docker.StartContainerAsync(id, ct); }
        catch (DockerException)
        {
            await docker.RemoveContainerAsync(id, force: true, ct: ct);
            throw;
        }
    }

    public async Task Start(string id, CancellationToken ct)
    {
        using var docker = connect();
        await docker.StartContainerAsync(id, ct);
    }

    public async Task Remove(string id, CancellationToken ct)
    {
        using var docker = connect();
        await docker.RemoveContainerAsync(id, force: true, ct: ct);
    }

    public async Task Connect(string network, string id, CancellationToken ct)
    {
        using var docker = connect();
        await docker.ConnectNetworkAsync(network, id, ct);
    }
}
