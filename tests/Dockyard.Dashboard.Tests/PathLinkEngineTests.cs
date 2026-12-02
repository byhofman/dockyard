using System.Text;
using System.Text.Json.Nodes;
using Dockyard.Dashboard.Features.Containers;
using Dockyard.Dashboard.Parts.Files;
using Dockyard.Engine;
using Dockyard.Engine.Transport;

namespace Dockyard.Dashboard.Tests;

// #409, #410 on a throwaway engine named by the environment: a container with a named volume, a bind mount and paths in
// its environment, stopped and running. Everything made here is removed again, also when a check fails.
public sealed class PathLinkEngineTests
{
    const string Image = "alpine:3.24";

    [Fact]
    public async Task Paths_that_are_in_the_container_link_and_a_file_copies_out()
    {
        if (Environment.GetEnvironmentVariable("DOCKYARD_TEST_ENDPOINT") is not { Length: > 0 } endpoint) { Assert.Skip("No test engine named"); return; }
        using var client = new DockerClient(DockerEndpoint.Parse(endpoint));
        var ct = TestContext.Current.CancellationToken;
        await client.PullImageAsync(Image, ct: ct);
        var name = "dockyard-test-" + Guid.NewGuid().ToString("N")[..8];
        await client.PostNodeAsync("volumes/create", new JsonObject { ["Name"] = name }, ct);
        string? id = null;
        var folder = Path.Combine(Path.GetTempPath(), name);
        try
        {
            id = (await client.PostNodeAsync($"containers/create?name={name}", new JsonObject
            {
                ["Image"] = Image,
                ["Cmd"] = new JsonArray("/bin/sleep", "300"),
                ["Env"] = new JsonArray("CONF=/etc/passwd", "PATH=/usr/sbin:/usr/bin:/nowhere/bin", "DOCS=https://example.com/etc/passwd"),
                ["Labels"] = new JsonObject { ["dockyard.test"] = "1" },
                ["HostConfig"] = new JsonObject { ["Binds"] = new JsonArray($"{name}:/data", "/etc:/host-etc:ro"), ["NetworkMode"] = "none" },
            }, ct))!["Id"]!.GetValue<string>();

            foreach (var running in new[] { false, true })
            {
                if (running) await client.PostNodeAsync($"containers/{id}/start", null, ct);
                var details = new InspectViewModel(await client.InspectContainerAsync(id, ct), s => s);
                var found = await PathProbe.FoldersAsync((path, token) => client.StatPathAsync(id, path, token), details.Paths(), ct);

                Assert.Equal(new Dictionary<string, bool> { ["/etc/passwd"] = false, ["/usr/sbin"] = true, ["/usr/bin"] = true, ["/data"] = true, ["/host-etc"] = true, ["/bin/sleep"] = false },
                    found);
                details.ShowPaths(found);
                var env = details.Sections.Single(s => s.Title == "Environment").Items;
                Assert.Equal(new ContainerLink(ContainerLinkKind.File, "/etc/passwd"), env.Single(e => e.Key == "CONF").Parts.Single().Link);
                Assert.Equal(["/usr/sbin", ":", "/usr/bin", ":/nowhere/bin"], env.Single(e => e.Key == "PATH").Parts.Select(p => p.Text));
                Assert.All(env.Single(e => e.Key == "DOCS").Parts, p => Assert.False(p.IsLink));
                var mounts = details.Sections.Single(s => s.Title == "Mounts").Items;
                Assert.Equal(new ContainerLink(ContainerLinkKind.Volume, name), mounts.Single(m => m.Key == "/data").Parts[0].Link);
                Assert.Equal(new ContainerLink(ContainerLinkKind.Folder, "/data"), mounts.Single(m => m.Key == "/data").KeyParts.Single().Link);
                Assert.Equal(new ContainerLink(ContainerLinkKind.HostFolder, "/etc"), mounts.Single(m => m.Key == "/host-etc").Parts[0].Link);

                List<string> opened = [];
                using var copies = new FileCopies((path, to, token) => ContainerFiles.SaveToAsync(client, id, path, to, token), opened.Add) { Folder = folder };
                var copy = await copies.OpenAsync("/etc/passwd", ct);
                Assert.Equal([copy], opened);
                Assert.StartsWith("root:", await File.ReadAllTextAsync(copy, Encoding.UTF8, ct));
            }
        }
        finally
        {
            if (id is not null) await client.RemoveContainerAsync(id, force: true);
            await client.RemoveVolumeAsync(name);
        }
        Assert.False(Directory.Exists(folder));
    }
}
