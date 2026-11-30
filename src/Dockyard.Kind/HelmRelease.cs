using System.IO.Compression;
using System.Text.Json.Nodes;

namespace Dockyard.Kind;

// One revision of a Helm release as Helm keeps it: a Secret of type helm.sh/release.v1 whose release is the release as
// JSON, gzipped and base64 encoded once more inside the Secret's own base64. Values are what was given, not the chart's.
sealed record HelmRelease(string Name, string Namespace, int Revision, string Status, string Chart, string ChartVersion, string Values, string Manifest)
{
    public const string SecretType = "helm.sh/release.v1";

    public static bool IsReleaseSecret(JsonObject o) => (string?)o["kind"] == "Secret" && (string?)o["type"] == SecretType;

    public static HelmRelease? FromSecret(JsonObject secret)
    {
        if (!IsReleaseSecret(secret) || (string?)secret["data"]?["release"] is not { } data) return null;
        try
        {
            var inner = Convert.FromBase64String(System.Text.Encoding.ASCII.GetString(Convert.FromBase64String(data)));
            if (inner is [0x1f, 0x8b, ..])
            {
                using var gzip = new GZipStream(new MemoryStream(inner), CompressionMode.Decompress);
                using var plain = new MemoryStream();
                gzip.CopyTo(plain);
                inner = plain.ToArray();
            }
            if (JsonNode.Parse(inner) is not JsonObject r) return null;
            return new HelmRelease(
                (string?)r["name"] ?? "",
                (string?)r["namespace"] ?? "",
                (int?)r["version"] ?? 0,
                (string?)r["info"]?["status"] ?? "",
                (string?)r["chart"]?["metadata"]?["name"] ?? "",
                (string?)r["chart"]?["metadata"]?["version"] ?? "",
                r["config"]?.ToJsonString() ?? "{}",
                (string?)r["manifest"] ?? "");
        }
        catch (Exception e) when (e is FormatException or InvalidDataException or System.Text.Json.JsonException) { return null; }
    }
}
