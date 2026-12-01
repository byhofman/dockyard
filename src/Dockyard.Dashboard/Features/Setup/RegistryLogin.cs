namespace Dockyard.Dashboard.Features.Setup;

sealed record RegistryLogin(string Server, string? Username)
{
    public string Title => Registries.IsDockerHub(Server) ? "Docker Hub" : Server;
}
