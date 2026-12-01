using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Shell;

namespace Dockyard.Dashboard.Features.Setup;

// The registries docker is logged in to, read again each time the tab is shown: docker login on the command line changes
// the same list.
sealed class RegistriesViewModel : Observable
{
    public const string Text = "docker login and docker logout with the same credential store as the command line, so a login here works there too, and the other way round.";

    readonly IRegistries registries;
    readonly ShellViewModel? shell;
    IReadOnlyList<RegistryItem> items = [];
    string? error;
    bool loading;

    public RegistriesViewModel(IRegistries registries, ShellViewModel? shell = null)
    {
        this.registries = registries;
        this.shell = shell;
        LoginCommand = new Command(() => { AskLogin(null); return Task.CompletedTask; });
    }

    public IReadOnlyList<RegistryItem> Items { get => items; private set { if (Set(ref items, value)) Raise(nameof(IsEmpty)); } }
    public string? Error { get => error; private set { if (Set(ref error, value)) Raise(nameof(HasError), nameof(IsEmpty)); } }
    public bool HasError => error is not null;
    public bool IsLoading { get => loading; private set { if (Set(ref loading, value)) Raise(nameof(IsEmpty)); } }
    public bool IsEmpty => !loading && error is null && items.Count == 0;
    public Command LoginCommand { get; }

    public async Task Load()
    {
        IsLoading = true;
        try
        {
            var logins = await registries.List();
            Items = [.. logins.Select(l => new RegistryItem(l, AskLogin, AskLogout))];
            Error = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            Error = $"docker's config.json could not be read: {Failures.Explain(ex, "registries")}";
        }
        finally { IsLoading = false; }
    }

    public void AskLogin(RegistryLogin? again)
    {
        var server = new DialogField("Registry", again is null || Registries.IsDockerHub(again.Server) ? "" : again.Server, "Docker Hub, or a host such as ghcr.io");
        var user = new DialogField("User name", again?.Username ?? "");
        var password = DialogField.Secret("Password or access token");
        var dialog = new Dialog(again is null ? "Log in to a registry" : $"Log in to {again.Title}", Text, "Log in", async d =>
        {
            var target = server.Value.Length == 0 ? "Docker Hub" : server.Value;
            d.Report($"Logging in to {target}…");
            try { await registries.Login(server.Value, user.Value, password.Text); }
            finally { password.Text = ""; }
            await Load();
            shell?.ShowInfo($"Logged in to {target}");
        }, fields: [server, user, password], canConfirm: _ => user.Value.Length > 0 && password.Text.Length > 0);
        shell?.Open(dialog);
    }

    void AskLogout(RegistryLogin login)
    {
        var dialog = new Dialog($"Log out of {login.Title}?",
            "docker forgets the credential for it, on the command line too. Pulling its private images needs a login again.", "Log out", async d =>
            {
                d.Report($"Logging out of {login.Title}…");
                await registries.Logout(login.Server);
                await Load();
            }, danger: true);
        shell?.Open(dialog);
    }
}

sealed class RegistryItem(RegistryLogin login, Action<RegistryLogin> loginAgain, Action<RegistryLogin> logout)
{
    public RegistryLogin Login => login;
    public string Title => login.Title;
    public string Detail => login.Username is { } user ? $"as {user}" : "user name not known";
    public Command LoginAgainCommand { get; } = new(() => { loginAgain(login); return Task.CompletedTask; });
    public Command LogoutCommand { get; } = new(() => { logout(login); return Task.CompletedTask; });
}
