namespace Dockyard.Dashboard.Features.Setup;

interface IRegistries
{
    Task<IReadOnlyList<RegistryLogin>> List();
    Task Login(string? server, string username, string password);
    Task Logout(string server);
}
