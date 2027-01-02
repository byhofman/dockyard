using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;

namespace Dockyard.Dashboard.Controls;

// One component: its name, where it comes from, what it needs or why it is required, its version and an update, and what can be
// done with it. With ShowsPick it is a choice instead, for the setup; a required one is picked and cannot be unpicked.
sealed class ComponentRowView : Grid
{
    public static readonly StyledProperty<string?> TitleProperty = AvaloniaProperty.Register<ComponentRowView, string?>(nameof(Title));
    public static readonly StyledProperty<string?> NeedsProperty = AvaloniaProperty.Register<ComponentRowView, string?>(nameof(Needs));
    public static readonly StyledProperty<string?> UsedByProperty = AvaloniaProperty.Register<ComponentRowView, string?>(nameof(UsedBy));
    public static readonly StyledProperty<string?> HeldBackProperty = AvaloniaProperty.Register<ComponentRowView, string?>(nameof(HeldBack));
    public static readonly StyledProperty<string?> RequiredBecauseProperty = AvaloniaProperty.Register<ComponentRowView, string?>(nameof(RequiredBecause));
    public static readonly StyledProperty<string?> InstalledProperty = AvaloniaProperty.Register<ComponentRowView, string?>(nameof(Installed));
    public static readonly StyledProperty<string?> NewestProperty = AvaloniaProperty.Register<ComponentRowView, string?>(nameof(Newest));
    public static readonly StyledProperty<string?> SourceProperty = AvaloniaProperty.Register<ComponentRowView, string?>(nameof(Source));
    public static readonly StyledProperty<bool> CanAddProperty = AvaloniaProperty.Register<ComponentRowView, bool>(nameof(CanAdd));
    public static readonly StyledProperty<bool> CanRemoveProperty = AvaloniaProperty.Register<ComponentRowView, bool>(nameof(CanRemove));
    public static readonly StyledProperty<bool> CanUpdateProperty = AvaloniaProperty.Register<ComponentRowView, bool>(nameof(CanUpdate));
    public static readonly StyledProperty<string?> WaitTextProperty = AvaloniaProperty.Register<ComponentRowView, string?>(nameof(WaitText));
    public static readonly StyledProperty<string?> CheckErrorProperty = AvaloniaProperty.Register<ComponentRowView, string?>(nameof(CheckError));
    public static readonly StyledProperty<string?> NoVersionBecauseProperty = AvaloniaProperty.Register<ComponentRowView, string?>(nameof(NoVersionBecause));
    public static readonly StyledProperty<string?> TargetProperty = AvaloniaProperty.Register<ComponentRowView, string?>(nameof(Target));
    public static readonly StyledProperty<ICommand?> HoldCommandProperty = AvaloniaProperty.Register<ComponentRowView, ICommand?>(nameof(HoldCommand));
    public static readonly StyledProperty<string?> BusyTextProperty = AvaloniaProperty.Register<ComponentRowView, string?>(nameof(BusyText));
    public static readonly StyledProperty<bool> ShowsPickProperty = AvaloniaProperty.Register<ComponentRowView, bool>(nameof(ShowsPick));
    public static readonly StyledProperty<bool> IsPickedProperty =
        AvaloniaProperty.Register<ComponentRowView, bool>(nameof(IsPicked), defaultBindingMode: BindingMode.TwoWay);
    public static readonly StyledProperty<ICommand?> AddCommandProperty = AvaloniaProperty.Register<ComponentRowView, ICommand?>(nameof(AddCommand));
    public static readonly StyledProperty<ICommand?> RemoveCommandProperty = AvaloniaProperty.Register<ComponentRowView, ICommand?>(nameof(RemoveCommand));
    public static readonly StyledProperty<ICommand?> UpdateCommandProperty = AvaloniaProperty.Register<ComponentRowView, ICommand?>(nameof(UpdateCommand));
    public static readonly StyledProperty<object?> CommandParameterProperty = AvaloniaProperty.Register<ComponentRowView, object?>(nameof(CommandParameter));

    public string? Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string? Needs { get => GetValue(NeedsProperty); set => SetValue(NeedsProperty, value); }
    public string? UsedBy { get => GetValue(UsedByProperty); set => SetValue(UsedByProperty, value); }
    public string? HeldBack { get => GetValue(HeldBackProperty); set => SetValue(HeldBackProperty, value); }
    public string? RequiredBecause { get => GetValue(RequiredBecauseProperty); set => SetValue(RequiredBecauseProperty, value); }
    public string? Installed { get => GetValue(InstalledProperty); set => SetValue(InstalledProperty, value); }
    public string? Newest { get => GetValue(NewestProperty); set => SetValue(NewestProperty, value); }
    public string? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public bool CanAdd { get => GetValue(CanAddProperty); set => SetValue(CanAddProperty, value); }
    public bool CanRemove { get => GetValue(CanRemoveProperty); set => SetValue(CanRemoveProperty, value); }
    public bool CanUpdate { get => GetValue(CanUpdateProperty); set => SetValue(CanUpdateProperty, value); }
    public string? WaitText { get => GetValue(WaitTextProperty); set => SetValue(WaitTextProperty, value); }
    public string? CheckError { get => GetValue(CheckErrorProperty); set => SetValue(CheckErrorProperty, value); }
    public string? NoVersionBecause { get => GetValue(NoVersionBecauseProperty); set => SetValue(NoVersionBecauseProperty, value); }
    public string? Target { get => GetValue(TargetProperty); set => SetValue(TargetProperty, value); }
    public ICommand? HoldCommand { get => GetValue(HoldCommandProperty); set => SetValue(HoldCommandProperty, value); }
    public string? BusyText { get => GetValue(BusyTextProperty); set => SetValue(BusyTextProperty, value); }
    public bool ShowsPick { get => GetValue(ShowsPickProperty); set => SetValue(ShowsPickProperty, value); }
    public bool IsPicked { get => GetValue(IsPickedProperty); set => SetValue(IsPickedProperty, value); }
    public ICommand? AddCommand { get => GetValue(AddCommandProperty); set => SetValue(AddCommandProperty, value); }
    public ICommand? RemoveCommand { get => GetValue(RemoveCommandProperty); set => SetValue(RemoveCommandProperty, value); }
    public ICommand? UpdateCommand { get => GetValue(UpdateCommandProperty); set => SetValue(UpdateCommandProperty, value); }
    public object? CommandParameter { get => GetValue(CommandParameterProperty); set => SetValue(CommandParameterProperty, value); }

    protected override Type StyleKeyOverride => typeof(Grid);

    readonly CheckBox pick = new();
    readonly TextBlock title = new() { FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
    readonly SourceBadge source = new() { Margin = new Thickness(0, 1) };
    readonly TextBlock detail = new() { TextWrapping = TextWrapping.Wrap };
    readonly TextBlock usedBy = new() { TextWrapping = TextWrapping.Wrap };
    readonly StackPanel version = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0), MinWidth = 110, Spacing = 1 };
    readonly TextBlock installed = new() { HorizontalAlignment = HorizontalAlignment.Right };
    readonly TextBlock available = new() { HorizontalAlignment = HorizontalAlignment.Right };
    readonly StackPanel actions = new() { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(16, 0, 0, 0) };
    readonly Button update = Action("Update", "update");
    readonly Button add = Action("Add", null);
    // Quiet, and always there rather than on hover, so a keyboard and a touch screen reach it as well.
    readonly Button remove = Action("Remove", "ghost", LastWidth);
    const double NarrowWidth = 640;
    // Remove and Required stand in the same place, so what is before them lines up from row to row.
    const double LastWidth = 78;
    readonly Button hold = Action("Version…", "ghost");
    readonly Button required = new() { Focusable = true, MinWidth = LastWidth };
    readonly StackPanel busy = new() { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 4, 0, 0) };
    readonly TextBlock busyText = new() { VerticalAlignment = VerticalAlignment.Center };

    static Button Action(string text, string? style, double minWidth = 72)
    {
        var b = new Button { Content = text, MinWidth = minWidth, HorizontalContentAlignment = HorizontalAlignment.Center };
        b.Classes.Add("compact");
        if (style is not null) b.Classes.AddRange(style.Split(' '));
        return b;
    }

    public ComponentRowView()
    {
        // Shared across the rows of a screen, so versions and buttons line up from one card to the next.
        ColumnDefinitions =
        [
            new ColumnDefinition(GridLength.Auto),
            new ColumnDefinition(1, GridUnitType.Star),
            new ColumnDefinition(GridLength.Auto) { SharedSizeGroup = "ComponentVersion" },
            new ColumnDefinition(GridLength.Auto) { SharedSizeGroup = "ComponentUpdate" },
            new ColumnDefinition(GridLength.Auto) { SharedSizeGroup = "ComponentAction" },
        ];
        RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto)];
        pick.Classes.Add("pick");
        pick.IsCheckedChanged += (_, _) => IsPicked = pick.IsChecked == true;
        detail.Classes.Add("muted");
        detail.Classes.Add("small");
        usedBy.Classes.Add("muted");
        usedBy.Classes.Add("small");
        installed.Classes.Add("mono");
        available.Classes.Add("small");
        available.Token(TextBlock.ForegroundProperty, "AccentText");
        busyText.Classes.Add("muted");
        busyText.Classes.Add("small");
        required.Classes.Add("badge");
        var lockIcon = new PathIcon { Width = 12, Height = 12 };
        var requiredLabel = new StackPanel { Children = { lockIcon, new TextBlock { Text = "Required" } } };
        requiredLabel.Classes.Add("label");
        required.Content = requiredLabel;
        // A tooltip opens on hover only: focus and a tap open it as well.
        required.GotFocus += (_, _) => ToolTip.SetIsOpen(required, true);
        required.LostFocus += (_, _) => ToolTip.SetIsOpen(required, false);
        required.Click += (_, _) => ToolTip.SetIsOpen(required, !ToolTip.GetIsOpen(required));

        var heading = new WrapPanel { Children = { title, source } };
        var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2, Children = { heading, detail, usedBy, busy } };
        version.Children.Add(installed);
        version.Children.Add(available);
        actions.Children.Add(add);
        actions.Children.Add(hold);
        actions.Children.Add(remove);
        actions.Children.Add(required);
        busy.Children.Add(new ProgressBar { IsIndeterminate = true, Width = 60, MinWidth = 60, VerticalAlignment = VerticalAlignment.Center });
        busy.Children.Add(busyText);

        Place(pick, 0);
        Place(label, 1);
        Place(version, 2);
        update.Margin = new Thickness(16, 0, 0, 0);
        update.VerticalAlignment = VerticalAlignment.Center;
        Place(update, 3);
        Place(actions, 4);

        update.Click += (_, _) => Run(UpdateCommand);
        add.Click += (_, _) => Run(AddCommand);
        remove.Click += (_, _) => Run(RemoveCommand);
        hold.Click += (_, _) => Run(HoldCommand);
        AttachedToVisualTree += (_, _) => { if (this.FindResource("IconLock") is Geometry g) lockIcon.Data = g; };
        SizeChanged += (_, e) => Fit(e.NewSize.Width < NarrowWidth);
        Show();
    }

    // Under the text where the row is too narrow for both, so the name and description keep a readable width.
    void Fit(bool narrow)
    {
        SetRow(actions, narrow ? 1 : 0);
        SetColumn(actions, narrow ? 1 : 4);
        actions.HorizontalAlignment = narrow ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        actions.Margin = narrow ? new Thickness(0, 6, 0, 0) : new Thickness(16, 0, 0, 0);
    }

    static string Sentence(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    void Place(Control control, int column)
    {
        SetColumn(control, column);
        Children.Add(control);
    }

    void Run(ICommand? command)
    {
        if (command?.CanExecute(CommandParameter) == true) command.Execute(CommandParameter);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property.OwnerType == typeof(ComponentRowView)) Show();
    }

    void Show()
    {
        var isRequired = RequiredBecause is not null;
        title.Text = Title;
        var about = isRequired ? Sentence(RequiredBecause!) : Needs;
        var choice = Target is null ? null : NoVersionBecause is null ? $"Held at {Target}." : $"Held at {Target}, which cannot be had here. {NoVersionBecause}";
        var waitsFor = HeldBack is null ? null : $"{Newest} is not offered yet: {HeldBack}";
        usedBy.Text = UsedBy;
        usedBy.IsVisible = !ShowsPick && !string.IsNullOrEmpty(UsedBy);
        detail.Text = string.Join(' ', new[] { choice, waitsFor, about, ShowsPick ? null : CheckError }.Where(t => !string.IsNullOrEmpty(t)));
        detail.IsVisible = !string.IsNullOrEmpty(detail.Text);
        Avalonia.Automation.AutomationProperties.SetName(this, Title);

        pick.IsVisible = ShowsPick;
        pick.IsEnabled = !isRequired;
        pick.IsChecked = IsPicked || isRequired;
        Avalonia.Automation.AutomationProperties.SetName(pick, Title);

        var isBusy = !string.IsNullOrEmpty(BusyText);
        version.IsVisible = !ShowsPick;
        installed.Text = Installed ?? "Not installed";
        installed.Classes.Set("mono", Installed is not null);
        installed.Classes.Set("muted", Installed is null);
        installed.Classes.Set("small", Installed is null);
        var hasUpdate = CanUpdate && Newest is not null;
        var moves = hasUpdate && Target == Newest;
        var waits = !hasUpdate && WaitText is not null;
        var verb = moves ? "Move" : waits ? "Update now" : "Update";
        available.Text = CheckError is not null ? "not checked" : moves ? $"{Newest} chosen" : hasUpdate ? $"{Newest} available" : Target is not null && Target == Installed ? "held" : HeldBack is not null ? $"{Newest} held back" : WaitText;
        available.IsVisible = !string.IsNullOrEmpty(available.Text);
        update.Content = verb;
        update.IsVisible = (hasUpdate || waits) && !ShowsPick;
        update.Opacity = isBusy ? 0 : 1;
        update.IsEnabled = !isBusy;
        ToolTip.SetTip(update, moves ? $"Move {Title} to {Newest}, the version chosen for it" : waits ? $"Update {Title} to {Newest} without the wait" : hasUpdate ? $"Update {Title} to {Newest}" : null);

        source.Source = ShowsPick ? null : Source;

        busy.IsVisible = isBusy && !ShowsPick;
        busyText.Text = BusyText;
        // Kept in layout while busy, so the columns of every row stay where they are.
        actions.Opacity = isBusy ? 0 : 1;
        actions.IsEnabled = !isBusy;
        actions.IsVisible = !ShowsPick;
        add.IsVisible = CanAdd;
        hold.IsVisible = HoldCommand is not null && Installed is not null;
        ToolTip.SetTip(hold, NoVersionBecause is { } why ? why : Target is { } held ? $"{Title} is held at {held}" : $"Choose the version of {Title}");
        remove.IsVisible = CanRemove;
        required.IsVisible = isRequired;
        ToolTip.SetTip(required, isRequired ? $"Required: {RequiredBecause}" : null);
        Avalonia.Automation.AutomationProperties.SetName(required, isRequired ? $"Required: {RequiredBecause}" : null);
        foreach (var (button, action) in new[] { (update, verb), (add, "Add"), (remove, "Remove"), (hold, "Choose the version of") })
            Avalonia.Automation.AutomationProperties.SetName(button, $"{action} {Title}");
    }
}
