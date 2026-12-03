namespace Dockyard.Dashboard.Common;

sealed record AnsiSpan(int Start, int Length, AnsiColor? Foreground, AnsiColor? Background, bool Bold, bool Dim, bool Italic, bool Underline);
