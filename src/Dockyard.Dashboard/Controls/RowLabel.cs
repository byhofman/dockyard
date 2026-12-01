using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Dockyard.Dashboard.Controls;

// A row's name and the line under it.
sealed class RowLabel : StackPanel
{
    public static readonly StyledProperty<string?> TitleProperty = AvaloniaProperty.Register<RowLabel, string?>(nameof(Title));
    public static readonly StyledProperty<string?> DetailProperty = AvaloniaProperty.Register<RowLabel, string?>(nameof(Detail));
    public static readonly StyledProperty<bool> IsDetailMonoProperty = AvaloniaProperty.Register<RowLabel, bool>(nameof(IsDetailMono));
    public static readonly StyledProperty<string?> TitleTipProperty = AvaloniaProperty.Register<RowLabel, string?>(nameof(TitleTip));

    public string? Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string? Detail { get => GetValue(DetailProperty); set => SetValue(DetailProperty, value); }
    public bool IsDetailMono { get => GetValue(IsDetailMonoProperty); set => SetValue(IsDetailMonoProperty, value); }
    // The title's tooltip when it is not the title itself, such as the whole name of a shortened one.
    public string? TitleTip { get => GetValue(TitleTipProperty); set => SetValue(TitleTipProperty, value); }

    protected override Type StyleKeyOverride => typeof(StackPanel);

    readonly TextBlock title = new() { FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock detail = new() { TextTrimming = TextTrimming.CharacterEllipsis };

    public RowLabel()
    {
        VerticalAlignment = VerticalAlignment.Center;
        detail.Classes.Add("muted");
        detail.Classes.Add("small");
        Children.Add(title);
        Children.Add(detail);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TitleProperty)
        {
            title.Text = Title;
            ToolTip.SetTip(title, TitleTip ?? Title);
        }
        else if (change.Property == TitleTipProperty) ToolTip.SetTip(title, TitleTip ?? Title);
        else if (change.Property == DetailProperty)
        {
            detail.Text = Detail;
            detail.IsVisible = !string.IsNullOrEmpty(Detail);
        }
        else if (change.Property == IsDetailMonoProperty) detail.Classes.Set("mono", IsDetailMono);
    }
}
