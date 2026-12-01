using Dockyard.Dashboard.Common;

namespace Dockyard.Dashboard.Features.Setup;

sealed class RegistryItem(RegistryLogin login, Action<RegistryLogin> loginAgain, Action<RegistryLogin> logout)
{
    public RegistryLogin Login => login;
    public string Title => login.Title;
    public string Detail => login.Username is { } user ? $"as {user}" : "user name not known";
    public Command LoginAgainCommand { get; } = new(() => { loginAgain(login); return Task.CompletedTask; });
    public Command LogoutCommand { get; } = new(() => { logout(login); return Task.CompletedTask; });
}
