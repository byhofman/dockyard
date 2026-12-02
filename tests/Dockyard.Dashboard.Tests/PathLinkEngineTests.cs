using System.Text;
using System.Text.Json.Nodes;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Features.Containers;
using Dockyard.Dashboard.Parts.Files;
using Dockyard.Engine;
using Dockyard.Engine.Transport;
using Dockyard.Hosts;
using Dockyard.Tests.Shared;

namespace Dockyard.Dashboard.Tests;

// #409, #410 on a throwaway engine named by the environment: a container with a named volume, a bind mount and paths in
// its environment, stopped and running. Everything made here is removed again, also when a check fails.
[Trait("Kind", "Engine")]
[Trait("Component", "PathLinks")]
public sealed class PathLinkEngineTests
{
    const string Image = "alpine:3.24";

    [OptInFact(OptIn.Engine)]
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

    // #421 on Windows' Linux engine: a bind mount asked for by Windows path comes back as /c/..., which is that folder
    // again here, and Compose's labels and a drive path in the environment are found on this computer.
    [OptInFact(OptIn.Engine)]
    public async Task A_Windows_bind_source_and_host_paths_lead_back_to_this_computer()
    {
        if (Environment.GetEnvironmentVariable("DOCKYARD_TEST_ENDPOINT") is not { Length: > 0 } endpoint) { Assert.Skip("No test engine named"); return; }
        if (!OperatingSystem.IsWindows()) { Assert.Skip("Windows' Linux engine only"); return; }
        using var client = new DockerClient(DockerEndpoint.Parse(endpoint));
        var ct = TestContext.Current.CancellationToken;
        await client.PullImageAsync(Image, ct: ct);
        var name = "dockyard-test-" + Guid.NewGuid().ToString("N")[..8];
        var project = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), name, "sample app")).FullName;
        var compose = Path.Combine(project, "compose.yaml");
        await File.WriteAllTextAsync(compose, "services: {}\n", ct);
        string? id = null;
        try
        {
            id = (await client.PostNodeAsync($"containers/create?name={name}", new JsonObject
            {
                ["Image"] = Image,
                ["Cmd"] = new JsonArray("/bin/sleep", "300"),
                ["Env"] = new JsonArray($"SITE={project}"),
                ["Labels"] = new JsonObject
                {
                    ["com.docker.compose.project.working_dir"] = project,
                    ["com.docker.compose.project.config_files"] = $"{compose},{Path.Combine(project, "gone.yaml")}",
                },
                ["HostConfig"] = new JsonObject { ["Binds"] = new JsonArray($"{project}:/site:ro"), ["NetworkMode"] = "none" },
            }, ct))!["Id"]!.GetValue<string>();
            await client.PostNodeAsync($"containers/{id}/start", null, ct);

            var inspect = await client.InspectContainerAsync(id, ct);
            var source = inspect.Mounts.Single().Source;
            Assert.StartsWith("/c/", source, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(project, HostFolder.For(HostOs.Windows, EngineId.Linux, client.Endpoint.Kind, client.IsWindows, source), StringComparer.OrdinalIgnoreCase);
            var listing = await client.StatPathAsync(id, "/site/compose.yaml", ct);
            Assert.True(listing is { IsDirectory: false });

            var details = new InspectViewModel(inspect, scope: HostPathScope.For(HostOs.Windows, EngineId.Linux, client.Endpoint.Kind, client.IsWindows));
            var found = await HostPaths.FindAsync(HostPaths.Stat, details.PathsHere(), ct);
            Assert.Equal(new Dictionary<string, HostItem> { [project] = HostItem.Folder, [compose] = HostItem.File }, found);
            details.ShowPathsHere(found);
            var labels = details.Sections.Single(s => s.Title == "Labels").Items;
            Assert.Equal(new ContainerLink(ContainerLinkKind.HostFolder, project), labels.Single(l => l.Key.EndsWith("working_dir")).Parts.Single().Link);
            Assert.Equal(new ContainerLink(ContainerLinkKind.HostFile, compose), labels.Single(l => l.Key.EndsWith("config_files")).Parts[0].Link);
            Assert.Equal(new ContainerLink(ContainerLinkKind.HostFolder, project), details.Sections.Single(s => s.Title == "Environment").Items.Single(e => e.Key == "SITE").Parts.Single(p => p.IsLink).Link);
        }
        finally
        {
            if (id is not null) await client.RemoveContainerAsync(id, force: true);
            Directory.Delete(Path.Combine(Path.GetTempPath(), name), recursive: true);
        }
    }
}
