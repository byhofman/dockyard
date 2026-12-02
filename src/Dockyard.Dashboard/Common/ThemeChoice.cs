using System.Text.Json.Serialization;

namespace Dockyard.Dashboard.Common;

[JsonConverter(typeof(JsonStringEnumConverter<ThemeChoice>))]
enum ThemeChoice { MatchSystem, Day, Night }
