using System.Net;
using System.Security.Cryptography;
using System.Text;
using Dockyard.Core;
using Dockyard.Hosts;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Updates")]
public sealed class PinnedTests : IDisposable
{
    readonly Upstream upstream = new();
    readonly PinnedDownloads pinned;
    readonly string dir = Directory.CreateTempSubdirectory("dockyard-pinned-tests").FullName;

    public PinnedTests() => pinned = new PinnedDownloads(new HttpClient(upstream));

    public void Dispose() => Directory.Delete(dir, recursive: true);

    sealed class Upstream : HttpMessageHandler
    {
        public Dictionary<string, string> Files { get; } = [];
        public List<string> Requested { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requested.Add(request.RequestUri!.ToString());
            return Task.FromResult(Files.TryGetValue(request.RequestUri!.ToString(), out var body)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    public static TheoryData<string, string> Publishers => new()
    {
        { "Compose", "https://github.com/docker/compose/releases/download/v1.2.3/docker-compose-linux-x86_64.sha256" },
        { "Buildx", "https://github.com/docker/buildx/releases/download/v1.2.3/checksums.txt" },
        { "Kind", "https://github.com/kubernetes-sigs/kind/releases/download/v1.2.3/kind-linux-amd64.sha256sum" },
        { "Kubectl", "https://dl.k8s.io/release/v1.2.3/bin/linux/amd64/kubectl.sha256" },
        { "Helm", "https://get.helm.sh/helm-v1.2.3-linux-amd64.tar.gz.sha256sum" },
    };

    static Release LinuxPin(string tool) => tool switch
    {
        "Compose" => DockerReleases.LinuxCompose,
        "Buildx" => DockerReleases.LinuxBuildx,
        "Kind" => Pinned.Kind("kind-linux-amd64"),
        "Kubectl" => Pinned.Kubectl("linux/amd64/kubectl"),
        _ => Pinned.Helm("linux-amd64.tar.gz"),
    };

    [Theory]
    [MemberData(nameof(Publishers))]
    public void A_chosen_version_s_checksum_is_where_its_publisher_puts_it(string tool, string checksums)
    {
        var chosen = PublishedVersions.Of(LinuxPin(tool), new SemVer(1, 2, 3));
        Assert.Equal(checksums, PublishedVersions.ChecksumUrl(Tools.All.Single(t => t.Id.ToString() == tool), chosen.DownloadUrl!));
    }

    [Theory]
    [InlineData("{0}")]
    [InlineData("{0} *kind-linux-amd64")]
    [InlineData("0000  other\n{0}  kind-linux-amd64\n")]
    public async Task A_chosen_version_is_only_kept_when_it_matches_its_publisher_s_checksum(string sums)
    {
        var pin = LinuxPin("Kind");
        var url = PublishedVersions.Of(pin, new SemVer(0, 30, 0)).DownloadUrl!;
        var target = Path.Combine(dir, "kind");
        upstream.Files[url] = "binary";
        upstream.Files[url + ".sha256sum"] = string.Format(sums, Sum("binary"));
        Assert.True(await pinned.IsPublished(Tools.Kind, pin, new SemVer(0, 30, 0)));
        Assert.False(await pinned.IsPublished(Tools.Kind, pin, new SemVer(0, 30, 9)));
        await pinned.Tool(Tools.Kind, pin, new SemVer(0, 30, 0), target);
        Assert.Equal("binary", File.ReadAllText(target));

        upstream.Files[url] = "replaced";
        await Assert.ThrowsAsync<InvalidOperationException>(() => pinned.Tool(Tools.Kind, pin, new SemVer(0, 30, 0), target));
        upstream.Files[url + ".sha256sum"] = "<html>not checksums</html>";
        await Assert.ThrowsAsync<InvalidOperationException>(() => pinned.Tool(Tools.Kind, pin, new SemVer(0, 30, 0), target));
        Assert.Equal("binary", File.ReadAllText(target));
    }

    // The publisher's word never stands in for the reviewed checksum of a version Dockyard brings by itself.
    [Fact]
    public async Task The_pinned_version_keeps_its_reviewed_checksum_also_when_it_is_chosen()
    {
        var pin = LinuxPin("Kind");
        upstream.Files[pin.DownloadUrl!] = "replaced";
        upstream.Files[pin.DownloadUrl! + ".sha256sum"] = Sum("replaced");
        await Assert.ThrowsAsync<InvalidOperationException>(() => pinned.Tool(Tools.Kind, pin, pin.Version, Path.Combine(dir, "kind")));
        Assert.DoesNotContain(upstream.Requested, r => r.EndsWith(".sha256sum"));
    }

    static string Sum(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

    // Everything any host or the image build asks for, on every platform, whatever system the tests run on.
    public static TheoryData<string> Downloads => new(
        DockerReleases.WindowsDocker.DownloadUrl!, DockerReleases.WindowsCompose.DownloadUrl!, DockerReleases.WindowsBuildx.DownloadUrl!,
        DockerReleases.LinuxDocker.DownloadUrl!, DockerReleases.LinuxCompose.DownloadUrl!, DockerReleases.LinuxBuildx.DownloadUrl!,
        Pinned.Docker("linux", "aarch64", "tgz").DownloadUrl!, Pinned.Compose("docker-compose-linux-aarch64").DownloadUrl!, Pinned.Buildx("linux-arm64").DownloadUrl!,
        MacReleases.Cli.DownloadUrl!, MacReleases.Compose.DownloadUrl!, MacReleases.Buildx.DownloadUrl!, MacReleases.CredentialHelper.DownloadUrl!, MacReleases.Gvproxy.DownloadUrl!,
        Pinned.CredentialHelper("wincred", "windows-amd64.exe").DownloadUrl!, Pinned.CredentialHelper("secretservice", "linux-amd64").DownloadUrl!,
        Pinned.Kind("kind-windows-amd64").DownloadUrl!, Pinned.Kind("kind-darwin-arm64").DownloadUrl!, Pinned.Kind("kind-linux-amd64").DownloadUrl!,
        Pinned.Kubectl("windows/amd64/kubectl.exe").DownloadUrl!, Pinned.Kubectl("darwin/arm64/kubectl").DownloadUrl!, Pinned.Kubectl("linux/amd64/kubectl").DownloadUrl!,
        Pinned.Helm("windows-amd64.zip").DownloadUrl!, Pinned.Helm("darwin-arm64.tar.gz").DownloadUrl!, Pinned.Helm("linux-amd64.tar.gz").DownloadUrl!);

    [Theory]
    [MemberData(nameof(Downloads))]
    public void Every_download_has_a_pinned_checksum_over_https(string url)
    {
        Assert.StartsWith("https://", url);
        Assert.Matches("^[0-9a-f]{64}$", Pinned.Sha256Of(url));
    }

    [Fact]
    public void Nothing_is_pinned_that_no_one_downloads()
    {
        Assert.Equal(Downloads.Select(row => row.Data).Order(), Pinned.PinnedUrls.Order());
    }

    [Fact]
    public async Task The_dockyard_source_on_windows_installs_what_updates_compare_against()
    {
        if (!OperatingSystem.IsWindows()) return;
        var http = new HttpClient(upstream);
        var releases = new ComponentReleases(_ => Task.FromResult<SemVer?>(null), () => false, null, http, _ => null);
        IDockyardSource source = new WindowsDockyardSource(releases, new PinnedDownloads(http));
        foreach (var tool in Tools.All)
            Assert.Equal(await WindowsVersions.Latest(releases, tool.Id), source.Pinned(tool));
    }

    [Fact]
    public void A_release_is_the_pinned_version_and_never_a_newer_tag()
    {
        Assert.Equal("https://github.com/docker/compose/releases/download/v5.6.1/docker-compose-linux-x86_64", DockerReleases.LinuxCompose.DownloadUrl);
        Assert.Equal("https://github.com/docker/buildx/releases/download/v0.38.1/buildx-v0.38.1.linux-amd64", DockerReleases.LinuxBuildx.DownloadUrl);
        Assert.Equal("https://download.docker.com/win/static/stable/x86_64/docker-29.9.2.zip", DockerReleases.WindowsDocker.DownloadUrl);
        Assert.Equal(new Version(29, 9, 2), DockerReleases.WindowsDocker.Version);
        var kind = Tools.Pinned(Tools.Kind);
        Assert.Matches(@"^https://github.com/kubernetes-sigs/kind/releases/download/v[\d.]+/kind-(windows|darwin|linux)-(amd64|arm64)$", kind.DownloadUrl);
        Assert.Equal("https://dl.k8s.io/release/v1.37.2/bin/linux/amd64/kubectl", Pinned.Kubectl("linux/amd64/kubectl").DownloadUrl);
        Assert.Equal("https://get.helm.sh/helm-v4.3.2-windows-amd64.zip", Pinned.Helm("windows-amd64.zip").DownloadUrl);
        Assert.Equal(kind.Version, SemVer.FindPlain(kind.Tag));
    }

    [Fact]
    public void A_file_that_is_not_pinned_is_refused_before_anything_is_downloaded()
    {
        var e = Assert.Throws<InvalidOperationException>(() => Pinned.Sha256Of("https://github.com/docker/compose/releases/download/v9.9.9/docker-compose-linux-x86_64"));

        Assert.Contains("no pinned checksum", e.Message);
        Assert.Empty(upstream.Requested);
    }

    [Fact]
    public void Versions_are_read_as_the_shell_and_the_image_build_read_them()
    {
        var versions = Pinned.ParseVersions("# comment\nDOCKER=29.9.2\r\n\nKIND=0.33.0\n");

        Assert.Equal(new Dictionary<string, string> { ["DOCKER"] = "29.9.2", ["KIND"] = "0.33.0" }, versions);
    }

    [Fact]
    public async Task A_download_that_matches_the_pinned_checksum_is_put_in_place_and_executable()
    {
        upstream.Files["https://example.com/kind"] = "the real kind";
        var target = Path.Combine(dir, "kind");

        await pinned.Download("https://example.com/kind", Sum("the real kind"), target);

        Assert.Equal("the real kind", File.ReadAllText(target));
        if (!OperatingSystem.IsWindows()) Assert.True(File.GetUnixFileMode(target).HasFlag(UnixFileMode.UserExecute));
    }

    [Fact]
    public async Task A_download_that_does_not_match_fails_and_leaves_what_was_there()
    {
        upstream.Files["https://example.com/kind"] = "something else";
        var target = Path.Combine(dir, "kind");
        File.WriteAllText(target, "the kind that was there");

        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => pinned.Download("https://example.com/kind", Sum("the real kind"), target));

        Assert.Contains("Checksum mismatch", e.Message);
        Assert.Equal("the kind that was there", File.ReadAllText(target));
        Assert.Equal(["kind"], Directory.GetFiles(dir).Select(Path.GetFileName));
    }

    [Theory]
    [InlineData("kind")]
    [InlineData("kubectl")]
    [InlineData("helm")]
    public void The_kubernetes_tools_are_components_with_a_flag_on_every_platform(string flag)
    {
        var tool = Tools.Standalone.Single(t => t.Flag == flag);
        Assert.Contains(flag, ComponentRules.KnownFlags);
#pragma warning disable CA1416 // Only the catalogs, which are plain data on any system.
        var mac = MacHost.Catalog.Single(c => c.Id == tool.Id);
        Assert.Equal(flag, mac.Flag);
        Assert.True(mac.IsOptional);
        Assert.Contains(WindowsHost.Catalog, c => c.Id == tool.Id && c.Flag == flag);
        Assert.Contains(LinuxHost.Catalog, c => c.Id == tool.Id && c.Flag == flag);
#pragma warning restore CA1416
    }

    [Fact]
    public void Removing_the_Windows_engine_keeps_the_tools_with_the_CLI()
    {
        Assert.True(WindowsEngineFiles.Keep("docker.exe"));
        Assert.True(WindowsEngineFiles.Keep("kind.exe"));
        Assert.True(WindowsEngineFiles.Keep("kubectl.exe"));
        Assert.True(WindowsEngineFiles.Keep("helm.exe"));
        Assert.True(WindowsEngineFiles.Keep("docker-credential-wincred.exe"));
        Assert.False(WindowsEngineFiles.Keep("dockerd.exe"));
    }
}
