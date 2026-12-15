using System.Net;

namespace Dockyard.Setup.Tests;

// github.com's release downloads, from a table of URLs; anything else is 404.
sealed class FakeGitHub : HttpMessageHandler
{
    public Dictionary<string, Func<HttpResponseMessage>> Routes { get; } = [];
    public List<string> Requested { get; } = [];
    public HttpStatusCode? Refuse { get; set; }

    public void Serve(string url, string body) => Routes[url] = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) };
    public void Serve(string url, byte[] body) => Routes[url] = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var url = request.RequestUri!.ToString();
        Requested.Add(url);
        if (Refuse is { } status) return Task.FromResult(new HttpResponseMessage(status));
        return Task.FromResult(Routes.TryGetValue(url, out var response) ? response() : new HttpResponseMessage(HttpStatusCode.NotFound));
    }
}
