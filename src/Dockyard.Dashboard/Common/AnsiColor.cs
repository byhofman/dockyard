namespace Dockyard.Dashboard.Common;

// A colour from a program's output: one of the 16 terminal colours, which follow the theme, or an exact one.
readonly record struct AnsiColor(int Index, byte R = 0, byte G = 0, byte B = 0)
{
    public bool IsPalette => Index >= 0;
    public static AnsiColor Palette(int index) => new(index);
    public static AnsiColor Rgb(byte r, byte g, byte b) => new(-1, r, g, b);
}
