using System.Reflection;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Features.Resources;
using Dockyard.Dashboard.Parts.Files;
using Dockyard.Dashboard.Shell;
using Dockyard.Dashboard.Store;
using Dockyard.Engine;
using Dockyard.Engine.Transport;
using Dockyard.Setup;

namespace Dockyard.Dashboard.Tests;

// Fictive data and fakes shared by the dashboard tests and the screens tool (tools/Dockyard.Screens): a Mac's catalog,
// image and volume files, an image to scan, and a session on no engine.
static class Fictive
{
    public static readonly DateTimeOffset When = new(2026, 11, 3, 9, 30, 0, TimeSpan.Zero);

    static FileEntry Dir(string name, long size) => new(name, true, size, null, When, default, 0, 0);
    static FileEntry File(string name, long size, string? link = null) => new(name, false, size, link, When, default, 0, 0);

    internal sealed class FakeSource(string root, bool canWrite, Dictionary<string, FileEntry[]> folders, Dictionary<string, string> texts) : IFileSource
    {
        public string Root => root;
        public bool CanWrite => canWrite;
        public Task<IReadOnlyList<FileEntry>> ListAsync(string directory, IProgress<string> status, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<FileEntry>>(folders[directory]);
        public Task<FileContent> ReadAsync(string path, int maxBytes, CancellationToken ct) =>
            Task.FromResult(new FileContent(System.Text.Encoding.UTF8.GetBytes(texts[path]), false, File(path[(path.LastIndexOf('/') + 1)..], texts[path].Length)));
        public Task SaveToAsync(string path, Stream destination, CancellationToken ct) => Task.CompletedTask;
        public Task WriteAsync(string directory, string name, Stream content, FileEntry? like, CancellationToken ct) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    public static FakeSource ImageFiles() => new("/", false, new()
    {
        ["/"] = [Dir("app", 48_200_000), Dir("bin", 1_100_000), Dir("etc", 412_000), Dir("usr", 61_000_000), Dir("var", 2_300_000)],
        ["/app"] = [Dir("wwwroot", 3_900_000), File("Contoso.Web.dll", 1_240_000), File("Contoso.Web.deps.json", 18_400), File("appsettings.json", 642)],
    }, new()
    {
        ["/app/appsettings.json"] = "{\n  \"Logging\": { \"LogLevel\": { \"Default\": \"Information\" } },\n  \"AllowedHosts\": \"*\",\n  \"Shop\": { \"Name\": \"Contoso Coffee\", \"Currency\": \"EUR\" }\n}\n",
    });

    public static FakeSource VolumeFiles() => new("/volume", false, new()
    {
        ["/volume"] = [Dir("pgdata", 0), File("PG_VERSION", 3), File("northwind-export.sql", 2_400_000)],
    }, new() { ["/volume/PG_VERSION"] = "17\n" });

    public static void Set(object target, string member, object? value)
    {
        var type = target.GetType();
        if (type.GetField(member, BindingFlags.Instance | BindingFlags.NonPublic) is { } field) field.SetValue(target, value);
        else type.GetProperty(member, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(target, value);
    }

    public static void Call(object target, string method) =>
        target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, []);

    public static EngineSession Session(string context, string endpoint)
    {
        var session = new EngineSession();
        Set(session, "client", new DockerClient(DockerEndpoint.Parse(endpoint)));
        Set(session, "ContextName", context);
        return session;
    }


    public const string ScanJson = """
        {"matches":[
          {"vulnerability":{"id":"CVE-2026-107891","severity":"High","fix":{"versions":["1.2.5-r4"],"state":"fixed"}},"artifact":{"name":"musl","version":"1.2.5-r3","type":"apk"}},
          {"vulnerability":{"id":"GHSA-4x2p-9qv7-3m8c","severity":"Critical","fix":{"versions":["4.17.21"],"state":"fixed"}},"artifact":{"name":"lodash","version":"4.17.15","type":"npm"}},
          {"vulnerability":{"id":"CVE-2025-60876","severity":"Medium","fix":{"versions":[],"state":""}},"artifact":{"name":"busybox","version":"1.36.1-r31","type":"apk"}},
          {"vulnerability":{"id":"CVE-2024-5535","severity":"Low","fix":{"versions":["3.3.1-r1"],"state":"fixed"}},"artifact":{"name":"libssl3","version":"3.3.1-r0","type":"apk"}}
        ]}
        """;

    public static ImagesViewModel ScannableImages(ShellViewModel shell, List<IReadOnlyList<string>> calls, int exit = 0, string output = ScanJson, string error = "")
    {
        var vm = TestSections.Images(shell, Session("linux", "unix:///nonexistent.sock"));
        vm.Scans = new ImageScans(Directory.CreateTempSubdirectory("dockyard-scans-test-").FullName);
        Set(vm, "images", new List<ImageSummary>
        {
            new() { Id = "sha256:3f1c9a7be2d4" + new string('0', 52), RepoTags = ["contoso/web:2.4"], Size = 116_000_000, Created = When.ToUnixTimeSeconds() },
            new() { Id = "sha256:8b20e4c1aa90" + new string('0', 52), RepoTags = ["fabrikam/worker:1.0"], Size = 74_500_000, Created = When.AddDays(-9).ToUnixTimeSeconds() },
        });
        Call(vm, "Recompute");
        vm.Docker = args =>
        {
            calls.Add(args);
            return Task.FromResult(args.Contains("volume") ? (0, "[]", "") : args[^1] == "update" ? (0, "", "") : (exit, output, error));
        };
        vm.Selected = vm.Rows[0];
        return vm;
    }

    public static IReadOnlyList<ComponentRow> MacRows(bool installed)
    {
        const string brew = "Homebrew", own = SettingDefinitions.DockyardSource;
        ComponentRow Row(string id, string title, string group, string? at, string? newest, string source, string? required, string? needs, string? flag, bool canRemove = false, bool engine = false) =>
            new(id, title, group, installed ? at : null, installed ? newest : null, source, required, needs, flag,
                CanAdd: installed && at is null && flag is not null, CanRemove: installed && canRemove && at is not null,
                CanUpdate: installed && at is not null && newest is not null && at != newest)
                {
                    Default = !installed || at is not null, HoldsContainers = engine,
                    NoVersionBecause = id == "DockerCli" ? "Homebrew installs only its newest version." : engine ? "It comes with the Dockyard engine. To change it, choose the version of the Dockyard engine." : null,
                };
        return
        [
            Row("DockyardCli", "Dockyard", "Dockyard", "0.14.0", "0.14.0", own, "it installs and updates everything else here. Uninstall removes it.", null, null),
            Row("Tray", "Dockyard menu bar app", "Dockyard", "0.14.0", "0.14.0", own, null, "Optional. Keeps the engine in the menu bar and starts at login.", "tray", canRemove: true),
            Row("Dashboard", "Dashboard", "Dockyard", "0.14.0", "0.14.0", own, null, "Optional. Opens from the menu bar.", "dashboard", canRemove: true),
            Row("LinuxEngine", "Docker Engine (Linux VM)", "Docker", "29.0.2", "29.0.2", own, "it runs your containers, and it is the only engine here. Uninstall removes it.", null, null, engine: true),
            Row("DockerCli", "Docker CLI", "Docker", "28.5.1", "29.0.2", brew, "the engine, Compose and Buildx are used through it.", null, null),
            Row("Compose", "Docker Compose", "Docker", "2.40.3", "2.40.3", brew, null, "Needs the Docker CLI. The dashboard's Compose actions use it.", "compose", canRemove: true),
            Row("Buildx", "Docker Buildx", "Docker", "0.29.1", "0.29.1", brew, null, "Needs the Docker CLI. docker build uses it.", "buildx", canRemove: true),
            Row("Kind", "kind (Kubernetes in Docker)", "Kubernetes", "0.29.0", "0.30.0", brew, null, "Local Kubernetes clusters in containers, on the Linux engine. The dashboard makes and runs its clusters with it.", "kind", canRemove: true),
            Row("Kubectl", "kubectl", "Kubernetes", "1.34.2", "1.34.2", brew, null, "The Kubernetes command line, for kind's clusters and any other.", "kubectl", canRemove: true),
            Row("Helm", "Helm", "Kubernetes", null, "3.19.2", brew, null, "Kubernetes packages. The dashboard installs Traefik and metrics-server into new clusters with it.", "helm", canRemove: true),
        ];
    }

    // A Windows PC with both engines and every tool installed, two of them with an update.
    public static IReadOnlyList<ComponentRow> WindowsRows()
    {
        const string winget = "winget", own = SettingDefinitions.DockyardSource;
        ComponentRow Row(string id, string title, string group, string at, string newest, string source, string? required, string? needs, string flag, bool engine = false) =>
            new(id, title, group, at, newest, source, required, needs, flag, CanAdd: false, CanRemove: required is null, CanUpdate: at != newest)
            {
                Default = true, HoldsContainers = engine,
                NoVersionBecause = engine ? "Docker publishes no checksums for its builds, so Dockyard brings only the version it was released with." : null,
                Target = id == "Kubectl" ? at : id == "Helm" ? newest : null,
            };
        return
        [
            Row("DockyardCli", "Dockyard", "Dockyard", "0.14.0", "0.14.0", own, null, "The dockyard command. It or the dashboard has to stay: either one updates and uninstalls Dockyard.", "cli"),
            Row("Tray", "Dockyard tray", "Dockyard", "0.14.0", "0.14.0", own, null, "Optional. Keeps the engines in the notification area and starts at logon.", "tray"),
            Row("Dashboard", "Dashboard", "Dockyard", "0.14.0", "0.14.0", own, null, "Optional. The only Dockyard window: containers, clusters, Setup and Settings.", "dashboard"),
            Row("LinuxEngine", "Docker Engine (Linux, WSL)", "Docker", "29.0.2", "29.0.2", own, null, "Linux containers. Its images stay when you remove it. One engine has to stay.", "linux-engine", engine: true),
            Row("Engine", "Docker Engine (Windows)", "Docker", "29.0.2", "29.0.2", own, null, "Windows containers. Its images stay when you remove it. One engine has to stay.", "windows-engine", engine: true),
            Row("DockerCli", "Docker CLI", "Docker", "29.0.1", "29.0.2", winget, "both engines, Compose and Buildx are used through it.", null, "docker-cli"),
            Row("Compose", "Docker Compose", "Docker", "2.40.3", "2.40.3", own, null, "Needs the Docker CLI. The dashboard's Compose actions use it.", "compose"),
            Row("Buildx", "Docker Buildx", "Docker", "0.29.1", "0.29.1", own, null, "Needs the Docker CLI. docker build uses it.", "buildx"),
            Row("Kind", "kind (Kubernetes in Docker)", "Kubernetes", "0.29.0", "0.30.0", winget, null, "Local Kubernetes clusters in containers. Needs the Linux engine; the dashboard makes and runs its clusters with it.", "kind"),
            Row("Kubectl", "kubectl", "Kubernetes", "1.34.2", "1.34.2", winget, null, "The Kubernetes command line, for kind's clusters and any other.", "kubectl"),
            Row("Helm", "Helm", "Kubernetes", "3.19.2", "3.18.6", winget, null, "Kubernetes packages. The dashboard installs Traefik and metrics-server into new clusters with it.", "helm"),
        ];
    }
}
