using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Styling;
using Dockyard.Dashboard.Features.Containers;

namespace Dockyard.Dashboard.Controls;

// A log line with the colours its program gave it, still selectable as plain text.
sealed class AnsiTextBlock : SelectableTextBlock
{
    public static readonly StyledProperty<AnsiLine?> LineProperty = AvaloniaProperty.Register<AnsiTextBlock, AnsiLine?>(nameof(Line));

    protected override Type StyleKeyOverride => typeof(SelectableTextBlock);

    public AnsiLine? Line { get => GetValue(LineProperty); set => SetValue(LineProperty, value); }

    public AnsiTextBlock() => ActualThemeVariantChanged += (_, _) => Build();

    // A line the program wrote to stderr: a mark in the gutter.
    protected override void RenderTextLayout(DrawingContext context, Point origin)
    {
        base.RenderTextLayout(context, origin);
        if (Classes.Contains("stderr") && Token("Muted") is { } mark) context.FillRectangle(new SolidColorBrush(mark), new Rect(0, 0, 2, Bounds.Height));
    }

    Color? Token(string key) => this.TryFindResource(key, ActualThemeVariant, out var value) && value is ISolidColorBrush brush ? brush.Color : null;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == LineProperty) Build();
    }

    void Build()
    {
        var text = Line?.Text ?? "";
        if (Line?.Spans is not { Count: > 0 } spans)
        {
            Inlines = null;
            Text = text;
            return;
        }
        var dark = ActualThemeVariant == ThemeVariant.Dark;
        var page = Token("Bg") ?? (dark ? Colors.Black : Colors.White);
        var inlines = new InlineCollection();
        var at = 0;
        foreach (var span in spans)
        {
            if (span.Start > at) inlines.Add(new Run(text[at..span.Start]));
            var end = Math.Min(text.Length, span.Start + span.Length);
            if (end <= span.Start) continue;
            var run = new Run(text[span.Start..end]);
            var back = span.Background is { } bg ? ToColor(bg, dark) : page;
            if (span.Background is not null) run.Background = new SolidColorBrush(back);
            if (span.Foreground is { } fg) run.Foreground = new SolidColorBrush(Legible(ToColor(fg, dark), back));
            if (span.Bold) run.FontWeight = FontWeight.Bold;
            if (span.Italic) run.FontStyle = FontStyle.Italic;
            if (span.Underline) run.TextDecorations = Avalonia.Media.TextDecorations.Underline;
            if (span.Dim && span.Foreground is null && Token("Muted") is { } muted) run.Foreground = new SolidColorBrush(muted);
            inlines.Add(run);
            at = end;
        }
        if (at < text.Length) inlines.Add(new Run(text[at..]));
        Inlines = inlines;
    }

    // The 16 colours as VS Code's terminal has them, one set for each theme so that black and white stay readable.
    static readonly uint[] DarkPalette =
    [
        0xFF000000, 0xFFCD3131, 0xFF0DBC79, 0xFFE5E510, 0xFF2472C8, 0xFFBC3FBC, 0xFF11A8CD, 0xFFE5E5E5,
        0xFF666666, 0xFFF14C4C, 0xFF23D18B, 0xFFF5F543, 0xFF3B8EEA, 0xFFD670D6, 0xFF29B8DB, 0xFFE5E5E5,
    ];

    static readonly uint[] LightPalette =
    [
        0xFF000000, 0xFFCD3131, 0xFF00BC00, 0xFF949800, 0xFF0451A5, 0xFFBC05BC, 0xFF0598BC, 0xFF555555,
        0xFF666666, 0xFFCD3131, 0xFF14CE14, 0xFFB5BA00, 0xFF0451A5, 0xFFBC05BC, 0xFF0598BC, 0xFFA5A5A5,
    ];

    public static Color ToColor(AnsiColor color, bool dark) => color.IsPalette
        ? Color.FromUInt32((dark ? DarkPalette : LightPalette)[color.Index & 15])
        : Color.FromRgb(color.R, color.G, color.B);

    public const double MinimumContrast = 4.5;

    // The colour moved towards white or black until it reads at AA on what is behind it, keeping its hue, as VS Code's
    // terminal does with its minimum contrast ratio.
    public static Color Legible(Color fg, Color bg)
    {
        if (Contrast(fg, bg) >= MinimumContrast) return fg;
        var toward = Luminance(bg) < 0.5 ? Colors.White : Colors.Black;
        if (Contrast(toward, bg) < MinimumContrast) toward = toward == Colors.White ? Colors.Black : Colors.White;
        for (var step = 1; step <= 20; step++)
        {
            var mixed = Mix(fg, toward, step / 20.0);
            if (Contrast(mixed, bg) >= MinimumContrast) return mixed;
        }
        return toward;
    }

    static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)Math.Round(a.R + (b.R - a.R) * t), (byte)Math.Round(a.G + (b.G - a.G) * t), (byte)Math.Round(a.B + (b.B - a.B) * t));

    public static double Contrast(Color a, Color b)
    {
        var (x, y) = (Luminance(a), Luminance(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    static double Luminance(Color c)
    {
        static double Channel(byte v)
        {
            var s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
    }
}
