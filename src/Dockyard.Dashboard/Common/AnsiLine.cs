namespace Dockyard.Dashboard.Common;

sealed record AnsiLine(string Text, IReadOnlyList<AnsiSpan> Spans)
{
    public static AnsiLine From(string raw)
    {
        var (text, spans) = AnsiText.Parse(raw);
        return new(text, spans);
    }
}
