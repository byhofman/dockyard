namespace Dockyard.Dashboard.Common;

// A piece of a shown value: plain text, or text that leads somewhere when clicked.
sealed record TextPart(string Text, object? Link = null, string? Tip = null)
{
    public bool IsLink => Link is not null;
}
