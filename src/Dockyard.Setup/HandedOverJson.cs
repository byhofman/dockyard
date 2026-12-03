using System.Text.Json;
using System.Text.Json.Serialization;

namespace Dockyard.Setup;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(HandedOverResult))]
partial class HandedOverJson : JsonSerializerContext;
