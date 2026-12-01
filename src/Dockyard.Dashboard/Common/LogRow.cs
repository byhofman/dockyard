namespace Dockyard.Dashboard.Common;

sealed record LogRow(AnsiLine Line, bool IsError, DateTimeOffset? Time = null)
{
    public string Text => Line.Text;
}
