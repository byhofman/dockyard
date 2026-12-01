using System.Text.Json.Serialization;

namespace Dockyard.Dashboard.Common;

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(DashboardSettings))]
[JsonSerializable(typeof(Dictionary<string, string>))]
partial class DashboardJson : JsonSerializerContext;
