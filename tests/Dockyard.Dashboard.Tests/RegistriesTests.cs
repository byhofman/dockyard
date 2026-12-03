using System.Text;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dockyard.Dashboard.Controls;
using Dockyard.Dashboard.Features.Setup;
using Dockyard.Dashboard.Shell;

namespace Dockyard.Dashboard.Tests;

[Trait("Kind", "Unit")]
[Trait("Kind", "Ui")]
[Trait("Component", "Registries")]
public sealed class RegistriesTests
{
    static Task Ui(Action test) =>
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RegistriesTests).Assembly).Dispatch(test, TestContext.Current.CancellationToken);

    sealed class FakeRegistries : IRegistries
    {
        public List<RegistryLogin> Logins { get; } = [];
        public List<string> Calls { get; } = [];
        public string? LoginFailure { get; set; }

        public Task<IReadOnlyList<RegistryLogin>> List() => Task.FromResult<IReadOnlyList<RegistryLogin>>([.. Logins]);

        public Task Login(string? server, string username, string password)
        {
            Calls.Add($"login {server} {username} {password}");
            if (LoginFailure is { } failure) throw new InvalidOperationException(failure);
            Logins.Add(new RegistryLogin(string.IsNullOrEmpty(server) ? Registries.DockerHub : server, username));
            return Task.CompletedTask;
        }

        public Task Logout(string server)
        {
            Calls.Add($"logout {server}");
            Logins.RemoveAll(l => l.Server == server);
            return Task.CompletedTask;
        }
    }

    static string Auth(string user, string password) => Convert.ToBase64String(Encoding.UTF8.GetBytes($"{user}:{password}"));

    [Fact]
    public void The_list_comes_from_config_json_with_user_names_from_the_credential_store_and_never_a_password()
    {
        var json = $$"""
            {
              "auths": {
                "https://index.docker.io/v1/": {},
                "registry.example.com": { "auth": "{{Auth("ci", "s3cret")}}" },
                "ghcr.io": {}
              },
              "credsStore": "wincred",
              "credHelpers": { "123.dkr.ecr.eu-west-1.amazonaws.com": "ecr-login" }
            }
            """;
        List<string> asked = [];
        IReadOnlyDictionary<string, string>? Store(string name)
        {
            asked.Add(name);
            return name switch
            {
                "wincred" => new Dictionary<string, string> { ["https://index.docker.io/v1/"] = "someone", ["https://ghcr.io"] = "octo", ["quay.io"] = "q" },
                _ => null,
            };
        }

        var logins = Registries.Parse(json, Store);

        Assert.Equal(
        [
            new RegistryLogin("https://index.docker.io/v1/", "someone"),
            new RegistryLogin("123.dkr.ecr.eu-west-1.amazonaws.com", null),
            new RegistryLogin("ghcr.io", "octo"),
            new RegistryLogin("quay.io", "q"),
            new RegistryLogin("registry.example.com", "ci"),
        ], logins);
        Assert.Equal("Docker Hub", logins[0].Title);
        Assert.Equal(["wincred", "ecr-login"], asked);
        Assert.DoesNotContain(logins, l => l.Username?.Contains("s3cret") == true);
    }

    [Fact]
    public void A_config_without_logins_lists_none()
    {
        Assert.Empty(Registries.Parse("""{ "currentContext": "linux" }""", _ => null));
        Assert.Empty(Registries.Parse("""{ "auths": {} }""", _ => null));
    }

    [Fact]
    public void Docker_s_message_is_kept_without_its_warning_about_where_the_credential_went()
    {
        var output = """
            WARNING! Your password will be stored unencrypted in /home/x/.docker/config.json.
            Configure a credential helper to remove this warning. See
            https://docs.docker.com/go/credential-store/

            Error response from daemon: Get "https://registry.example.com/v2/": unauthorized: incorrect username or password
            """;

        Assert.Equal("Error response from daemon: Get \"https://registry.example.com/v2/\": unauthorized: incorrect username or password", Registries.Message(output, "failed"));
        Assert.Equal("failed", Registries.Message("", "failed"));
    }

    [Fact]
    public Task Logging_in_hands_the_password_to_docker_and_forgets_it_then_lists_the_registry() => Ui(() =>
    {
        var registries = new FakeRegistries();
        var shell = TestShell.New();
        var page = new RegistriesViewModel(registries, shell.Notices);
        _ = page.Load();
        Assert.True(page.IsEmpty);

        page.LoginCommand.Execute(null);
        var dialog = shell.Notices.Dialog!;
        Assert.False(dialog.ConfirmCommand.CanExecute(null));
        dialog.Field("Registry").Text = "ghcr.io";
        dialog.Field("User name").Text = "octo";
        var password = dialog.Field("Password or access token");
        Assert.True(password.IsSecret);
        Assert.False(password.IsText);
        password.Text = "token";
        _ = dialog.Confirm();

        Assert.Equal(["login ghcr.io octo token"], registries.Calls);
        Assert.Equal("", password.Text);
        Assert.True(dialog.IsClosed);
        Assert.Equal("ghcr.io", Assert.Single(page.Items).Title);
        Assert.Equal("as octo", page.Items[0].Detail);
    });

    [Fact]
    public Task An_empty_registry_is_Docker_Hub_and_a_failed_login_shows_docker_s_message_in_the_dialog() => Ui(() =>
    {
        var registries = new FakeRegistries { LoginFailure = "unauthorized: incorrect username or password" };
        var shell = TestShell.New();
        var page = new RegistriesViewModel(registries, shell.Notices);

        page.LoginCommand.Execute(null);
        var dialog = shell.Notices.Dialog!;
        dialog.Field("User name").Text = "someone";
        dialog.Field("Password or access token").Text = "wrong";
        _ = dialog.Confirm();

        Assert.Equal(["login  someone wrong"], registries.Calls);
        Assert.False(dialog.IsClosed);
        Assert.Equal("unauthorized: incorrect username or password", dialog.Error);
        Assert.Equal("", dialog.Field("Password or access token").Text);
        Assert.Empty(page.Items);
    });

    [Fact]
    public Task Logging_out_asks_first_and_takes_the_registry_off_the_list() => Ui(() =>
    {
        var registries = new FakeRegistries();
        registries.Logins.Add(new RegistryLogin(Registries.DockerHub, "someone"));
        registries.Logins.Add(new RegistryLogin("ghcr.io", "octo"));
        var shell = TestShell.New();
        var page = new RegistriesViewModel(registries, shell.Notices);
        _ = page.Load();
        Assert.Equal(["Docker Hub", "ghcr.io"], page.Items.Select(i => i.Title));

        page.Items[1].LogoutCommand.Execute(null);
        Assert.Empty(registries.Calls);
        var dialog = shell.Notices.Dialog!;
        Assert.True(dialog.IsDanger);
        _ = dialog.Confirm();

        Assert.Equal(["logout ghcr.io"], registries.Calls);
        Assert.Equal(["Docker Hub"], page.Items.Select(i => i.Title));

        page.Items[0].LoginAgainCommand.Execute(null);
        Assert.Equal("", shell.Notices.Dialog!.Field("Registry").Text);
        Assert.Equal("someone", shell.Notices.Dialog!.Field("User name").Text);
    });

    [Fact]
    public Task The_tab_shows_a_row_per_registry_with_its_user() => Ui(() =>
    {
        var registries = new FakeRegistries();
        registries.Logins.Add(new RegistryLogin("ghcr.io", "octo"));
        var page = new RegistriesViewModel(registries);
        _ = page.Load();
        var window = new Window { Content = new RegistriesView { DataContext = page }, Width = 900, Height = 600 };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var row = Assert.Single(window.GetVisualDescendants().OfType<SettingRow>());
        Assert.Equal("ghcr.io", row.Title);
        Assert.Equal("as octo", row.Description);
        Assert.Contains(window.GetVisualDescendants().OfType<Button>(), b => b.Content as string == "Log in…");
        window.Close();
    });
}
