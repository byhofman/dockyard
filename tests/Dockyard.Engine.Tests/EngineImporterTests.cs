using System.Net;
using System.Text;
using Dockyard.Engine.Transport;

namespace Dockyard.Engine.Tests;

// #319: an import with volumes makes an empty image on each engine and removes each from its own engine. Run against
// two fake engines: this machine has no Docker Desktop to import from.
[Trait("Kind", "Unit")]
[Trait("Component", "Engine.Importer")]
public sealed class EngineImporterTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    sealed class FakeEngine(bool hasVolume, HttpStatusCode removeOwnImage = HttpStatusCode.OK) : HttpMessageHandler
    {
        public string? EmptyImage;
        public readonly List<string> RemovedImages = [];

        static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
            new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var uri = request.RequestUri!;
            var path = Uri.UnescapeDataString(uri.AbsolutePath).TrimStart('/');
            if (path == "_ping")
            {
                var ping = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("OK") };
                ping.Headers.Add("Api-Version", "1.47");
                ping.Headers.Add("Ostype", "linux");
                return Task.FromResult(ping);
            }
            path = path[(path.IndexOf('/') + 1)..];
            var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
            var method = request.Method.Method;
            return Task.FromResult((method, path) switch
            {
                ("GET", "networks") => Json("[]"),
                ("GET", "containers/json") => Json("[]"),
                ("GET", "images/json") => Json("[]"),
                ("GET", "volumes") => Json(hasVolume ? """{"Volumes":[{"Name":"data","Driver":"local","Mountpoint":"/v/data"}]}""" : """{"Volumes":[]}"""),
                ("GET", "volumes/data") => Json("""{"Name":"data","Labels":null}"""),
                ("POST", "images/create") => Created(query["repo"] + ":" + query["tag"]),
                ("POST", "volumes/create") => Json("{}", HttpStatusCode.Created),
                ("POST", "containers/create") => Json("""{"Id":"holder"}""", HttpStatusCode.Created),
                ("GET", "containers/holder/archive") => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[1024]) },
                ("PUT", "containers/holder/archive") => new HttpResponseMessage(HttpStatusCode.OK),
                ("DELETE", "containers/holder") => new HttpResponseMessage(HttpStatusCode.NoContent),
                ("DELETE", _) when path.StartsWith("images/", StringComparison.Ordinal) => Remove(path["images/".Length..]),
                _ => Json("""{"message":"not expected"}""", HttpStatusCode.InternalServerError),
            });
        }

        HttpResponseMessage Created(string image)
        {
            EmptyImage = image;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") };
        }

        HttpResponseMessage Remove(string image)
        {
            RemovedImages.Add(image);
            if (image != EmptyImage) return Json("""{"message":"No such image"}""", HttpStatusCode.NotFound);
            return removeOwnImage == HttpStatusCode.OK ? Json("[]") : Json("""{"message":"conflict: image is in use"}""", removeOwnImage);
        }
    }

    static DockerClient Client(FakeEngine engine) => new(DockerEndpoint.Parse("unix:///nonexistent-s14.sock"), engine);

    [Fact]
    public async Task Each_engine_s_empty_image_is_removed_from_that_engine()
    {
        var source = new FakeEngine(hasVolume: true);
        var target = new FakeEngine(hasVolume: false);
        List<string> log = [];

        var summary = await new EngineImporter(Client(source), Client(target), log.Add).RunAsync(Ct);

        Assert.Equal(1, summary.Volumes);
        Assert.NotEqual(source.EmptyImage, target.EmptyImage);
        Assert.Equal([source.EmptyImage!], source.RemovedImages);
        Assert.Equal([target.EmptyImage!], target.RemovedImages);
        Assert.DoesNotContain(log, l => l.Contains("stays behind"));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, false)]
    [InlineData(HttpStatusCode.Conflict, true)]
    public async Task An_empty_image_already_gone_is_fine_and_one_that_stays_is_named_with_its_engine(HttpStatusCode answer, bool named)
    {
        var source = new FakeEngine(hasVolume: true);
        var target = new FakeEngine(hasVolume: false, removeOwnImage: answer);
        List<string> log = [];

        await new EngineImporter(Client(source), Client(target), log.Add).RunAsync(Ct);

        var line = log.SingleOrDefault(l => l.Contains("stays behind"));
        if (!named) Assert.Null(line);
        else Assert.Equal($"The temporary image {target.EmptyImage} stays behind on the target: conflict: image is in use", line);
    }
}
