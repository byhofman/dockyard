using Dockyard.Dashboard.Common;

namespace Dockyard.Dashboard.Features.Containers;

// Parts is the value as shown, with what links somewhere; it can change once the links are known.
sealed class KeyValue(string key, string value, IReadOnlyList<TextPart>? parts = null) : Observable
{
    IReadOnlyList<TextPart> shown = parts ?? [new TextPart(value)];

    public string Key => key;
    public string Value => value;
    public IReadOnlyList<TextPart> Parts { get => shown; set => Set(ref shown, value); }
}
