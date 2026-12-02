using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using Dockyard.Dashboard.Common;

namespace Dockyard.Dashboard.Controls;

// A value whose parts can be links, in one selectable text so it wraps and copies as the plain value. The links are runs
// of the text rather than buttons: a click that selects nothing on one runs LinkCommand with that part's Link.
sealed class LinkedText : SelectableTextBlock
{
    public static readonly StyledProperty<IReadOnlyList<TextPart>?> PartsProperty =
        AvaloniaProperty.Register<LinkedText, IReadOnlyList<TextPart>?>(nameof(Parts));
    public static readonly StyledProperty<ICommand?> LinkCommandProperty =
        AvaloniaProperty.Register<LinkedText, ICommand?>(nameof(LinkCommand));
    // The tooltip away from the links.
    public static readonly StyledProperty<string?> PlainTipProperty = AvaloniaProperty.Register<LinkedText, string?>(nameof(PlainTip));

    public IReadOnlyList<TextPart>? Parts { get => GetValue(PartsProperty); set => SetValue(PartsProperty, value); }
    public ICommand? LinkCommand { get => GetValue(LinkCommandProperty); set => SetValue(LinkCommandProperty, value); }
    public string? PlainTip { get => GetValue(PlainTipProperty); set => SetValue(PlainTipProperty, value); }

    protected override Type StyleKeyOverride => typeof(SelectableTextBlock);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PartsProperty) Build();
        if (change.Property == PlainTipProperty) ToolTip.SetTip(this, PlainTip);
    }

    void Build()
    {
        var inlines = new InlineCollection();
        foreach (var part in Parts ?? [])
        {
            var run = new Run(part.Text);
            if (part.IsLink)
            {
                run.TextDecorations = Avalonia.Media.TextDecorations.Underline;
                run.Bind(TextElement.ForegroundProperty, this.GetResourceObservable("LinkText"));
            }
            inlines.Add(run);
        }
        Inlines = inlines;
    }

    // The part under a character of the whole text.
    public TextPart? PartAt(int index)
    {
        var start = 0;
        foreach (var part in Parts ?? [])
        {
            if (index >= start && index < start + part.Text.Length) return part;
            start += part.Text.Length;
        }
        return null;
    }

    TextPart? LinkAt(Point point)
    {
        var padding = Padding;
        var hit = TextLayout.HitTestPoint(point - new Point(padding.Left, padding.Top));
        return hit.IsInside && PartAt(hit.TextPosition) is { IsLink: true } part ? part : null;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var link = LinkAt(e.GetPosition(this));
        Cursor = link is null ? null : new Cursor(StandardCursorType.Hand);
        ToolTip.SetTip(this, link is null ? PlainTip : link.Tip);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        ToolTip.SetTip(this, PlainTip);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.InitialPressMouseButton != MouseButton.Left || SelectionStart != SelectionEnd) return;
        if (LinkAt(e.GetPosition(this)) is not { Link: { } target }) return;
        if (LinkCommand?.CanExecute(target) == true) LinkCommand.Execute(target);
        e.Handled = true;
    }
}
