using Dockyard.Dashboard.Common;

namespace Dockyard.Dashboard.Features.Containers;

// The parts are the key and value as shown, with what links somewhere; they change once the links are known.
sealed class KeyValue(string key, string value, IReadOnlyList<TextPart>? parts = null) : Observable
{
    IReadOnlyList<TextPart> shown = parts ?? [new TextPart(value)];
    IReadOnlyList<TextPart> shownKey = [new TextPart(key)];

    public string Key => key;
    public string Value => value;
    public IReadOnlyList<TextPart> Parts { get => shown; set => Set(ref shown, value); }
    public IReadOnlyList<TextPart> KeyParts { get => shownKey; set => Set(ref shownKey, value); }
}
