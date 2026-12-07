using Dockyard.Kind;

namespace Dockyard.Dashboard.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Clusters")]
public sealed class KindFailureTests
{
    // #453: kind's own stderr on macOS, with a Docker Hub token in the Keychain that Docker Hub no longer takes.
    const string StaleLogin = """
        Creating cluster "dev" ...
         • Ensuring node image (kindest/node:v1.37.0) 🖼️  ...
         ✗ Ensuring node image (kindest/node:v1.37.0) 🖼️
        ERROR: failed to create cluster: failed to pull image "kindest/node:v1.37.0@sha256:a1ed56cfb0e7b93589bdf97c8cd566405a265939e3620fc4f5de89adff580ae5": command "docker pull kindest/node:v1.37.0@sha256:a1ed56cfb0e7b93589bdf97c8cd566405a265939e3620fc4f5de89adff580ae5" failed with error: exit status 1

        Command Output: Error response from daemon: authentication required - incorrect username or password

        """;

    [Fact]
    public void A_pull_turned_down_for_a_saved_login_names_the_login_and_how_to_renew_or_remove_it()
    {
        var message = KindFailure.Message(StaleLogin, 1);

        Assert.StartsWith("Docker Hub turned down the login docker saved for it, so kindest/node:v1.37.0 could not be pulled", message);
        Assert.Contains("Registries in the dashboard", message);
        Assert.Contains("(docker logout)", message);
        Assert.EndsWith("docker said: Error response from daemon: authentication required - incorrect username or password", message);
    }

    [Fact]
    public void A_registry_other_than_Docker_Hub_is_named_with_its_own_logout()
    {
        var error = StaleLogin.Replace("kindest/node:", "ghcr.io/me/node:");

        var message = KindFailure.Message(error, 1);

        Assert.StartsWith("ghcr.io turned down", message);
        Assert.Contains("(docker logout ghcr.io)", message);
    }

    [Fact]
    public void Docker_Hubs_lockout_after_failed_logins_says_to_fix_the_login_and_wait()
    {
        var error = StaleLogin.Replace("authentication required - incorrect username or password",
            "error from registry: failed to resolve reference \"docker.io/kindest/node:v1.37.0\": failed to authorize: failed to fetch oauth token: unexpected status from POST request to https://auth.docker.io/token: 429 Too Many Requests");

        var message = KindFailure.Message(error, 1);

        Assert.StartsWith("Docker Hub takes no logins from this machine for a while", message);
        Assert.Contains("wait a few minutes", message);
    }

    [Fact]
    public void Other_failures_keep_kinds_last_line()
    {
        Assert.Equal("ERROR: node(s) already exist for a cluster with the name \"dev\"",
            KindFailure.Message("Creating cluster \"dev\" ...\nERROR: node(s) already exist for a cluster with the name \"dev\"\n", 1));
        Assert.Equal("kind exited with 3", KindFailure.Message("  \n", 3));
    }
}
