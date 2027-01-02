using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dockyard.Dashboard.Common;

namespace Dockyard.Dashboard.Shell;

public partial class MainWindow : Window
{
    public MainWindow() : this(WindowChrome.ForThisMachine) { }

    internal MainWindow(WindowChrome chrome) : this(chrome, () => Task.Run(ReducedMotion.Asked)) { }

    internal MainWindow(WindowChrome chrome, Func<Task<bool>> reducedMotion)
    {
        InitializeComponent();
        UseChrome(chrome);
        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, LeaveSearchOnPressElsewhere, RoutingStrategies.Tunnel, handledEventsToo: true);
        _ = reducedMotion().ContinueWith(asked => SearchWidth.Animate(SearchBox, asked.Result), CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.FromCurrentSynchronizationContext());
        Body.SizeChanged += (_, _) => LogDock.MaxHeight = LogPanel.MaxHeightFor(Body.Bounds.Height);
        EngineMenu.Opened += (_, _) => Dispatcher.UIThread.Post(FocusEngineMenu, DispatcherPriority.Loaded);
        DataContextChanged += (_, _) =>
        {
            if (DataContext is ShellViewModel vm)
                vm.Notices.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(Notices.HasDialog) && vm.Notices.HasDialog) Dispatcher.UIThread.Post(FocusDialog, DispatcherPriority.Loaded);
                };
            if (DataContext is ShellViewModel shell)
            {
                shell.Notices.Activity.Lines.CollectionChanged += (_, _) => ScrollActivityToEnd();
                shell.Notices.Activity.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ActivityLog.IsOpen) && shell.Notices.Activity.IsOpen) ScrollActivityToEnd(); };
            }
        };
    }

    // The empty parts of the top row drag the window, and a double-click on them maximizes it, as the system's title bar
    // would; the platform does both for the TitleBar role. What is on the row keeps its own input.
    void UseChrome(WindowChrome chrome)
    {
        TitleRow.Padding = new Thickness(TitleRow.Padding.Left + chrome.RowInset.Left, 0, TitleRow.Padding.Right + chrome.RowInset.Right, 0);
        if (!chrome.ExtendsIntoTitleBar) return;
        ExtendClientAreaToDecorationsHint = true;
        ExtendClientAreaTitleBarHeightHint = WindowChrome.RowHeight;
        WindowDecorationProperties.SetElementRole(TitleRow, WindowDecorationsElementRole.TitleBar);
        foreach (var own in new Control[] { Logo, SearchBox, Reconnecting, ThemeToggle, Gear })
            WindowDecorationProperties.SetElementRole(own, WindowDecorationsElementRole.User);
    }

    // The engine shown, or else the first thing that can take focus, so the menu works from the keyboard. Its focus shows
    // only when the menu was opened from the keyboard.
    void FocusEngineMenu()
    {
        var controls = EngineMenuPanel.GetVisualDescendants().OfType<InputElement>().Where(c => c.Focusable && c.IsEffectivelyVisible && c.IsEffectivelyEnabled).ToList();
        var target = controls.OfType<Controls.ChoiceRow>().FirstOrDefault(c => c.IsChecked == true) ?? controls.FirstOrDefault();
        target?.Focus(EngineButton.Classes.Contains(":focus-visible") ? NavigationMethod.Tab : NavigationMethod.Unspecified);
    }

    void EngineMenuKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || DataContext is not ShellViewModel shell) return;
        shell.Engine.IsMenuOpen = false;
        EngineButton.Focus(NavigationMethod.Tab);
        e.Handled = true;
    }

    // The activity list is in a tab's template, in one place or side by side, so it is found rather than named.
    void ScrollActivityToEnd() => Dispatcher.UIThread.Post(() =>
    {
        foreach (var list in this.GetVisualDescendants().OfType<ListBox>().Where(l => l.Classes.Contains("activitylist")))
            if (list.ItemCount > 0) list.ScrollIntoView(list.ItemCount - 1);
    }, DispatcherPriority.Background);

    void ResizeLogs(object? sender, VectorEventArgs e)
    {
        if (DataContext is ShellViewModel shell)
            shell.Logs.Height = LogPanel.Fit(LogDock.Bounds.Height - e.Vector.Y, Body.Bounds.Height);
    }

    void ResizeLogsByKey(object? sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Up or Key.Down) || DataContext is not ShellViewModel shell) return;
        shell.Logs.Height = LogPanel.Fit(LogDock.Bounds.Height + (e.Key == Key.Up ? LogPanel.KeyStep : -LogPanel.KeyStep), Body.Bounds.Height);
        e.Handled = true;
    }

    async void CopyActivity(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ShellViewModel shell && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            await clipboard.SetTextAsync(shell.Logs.Selected.Text);
    }

    void RefreshLogFiles(object? sender, EventArgs e)
    {
        if ((sender as Control)?.DataContext is LogTab { Logs: { } logs }) logs.RefreshFiles();
    }

    async void CopyColumn(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: LogTab tab } && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            await clipboard.SetTextAsync(tab.Text);
    }

    // The first field to type or choose in, or else the button that confirms, so Enter and Escape work without the mouse; Cancel when confirming
    // cannot be undone, or when there is nothing to confirm.
    void FocusDialog()
    {
        var controls = DialogLayer.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c.IsEffectivelyEnabled).ToList();
        var target = controls.FirstOrDefault(c => c is TextBox or ComboBox or AvaloniaEdit.Editing.TextArea { Focusable: true });
        target ??= controls.OfType<Button>().LastOrDefault(b => b.Classes.Contains("primary") || b.IsCancel);
        target?.Focus(NavigationMethod.Tab);
    }

    // The scrim stops the mouse, but Tab would walk on into the window behind the dialog.
    void CycleDialogFocus(bool back)
    {
        var stops = DialogLayer.GetVisualDescendants().OfType<InputElement>()
            .Where(c => c.Focusable && c.IsEffectivelyVisible && c.IsEffectivelyEnabled && KeyboardNavigation.GetIsTabStop(c))
            .ToList();
        stops = stops.Where(c => !stops.Any(other => other != c && other.IsVisualAncestorOf(c))).ToList();
        if (stops.Count == 0) return;
        var focused = FocusManager?.GetFocusedElement() as Visual;
        var at = stops.FindIndex(c => c == focused || (focused is not null && c.IsVisualAncestorOf(focused)));
        var next = at < 0 ? (back ? stops.Count - 1 : 0) : (at + (back ? stops.Count - 1 : 1)) % stops.Count;
        stops[next].Focus(NavigationMethod.Tab);
    }

    void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is ShellViewModel { Notices.Dialog: { } dialog })
        {
            if (e.Key == Key.Escape)
            {
                dialog.CancelCommand.Execute(null);
                e.Handled = true;
            }
            else if (e.Key == Key.Tab)
            {
                CycleDialogFocus(back: e.KeyModifiers.HasFlag(KeyModifiers.Shift));
                e.Handled = true;
            }
            return;
        }
        if (e.Key == Key.K && e.KeyModifiers.HasFlag(ShellViewModel.ShortcutModifier))
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
        else if (SearchBox.IsFocused && DataContext is ShellViewModel shell && shell.IsSearchOpen && e.Key is Key.Down or Key.Up or Key.Enter or Key.Escape)
        {
            if (e.Key == Key.Escape) LeaveSearch();
            else if (e.Key == Key.Enter) shell.OpenHit();
            else shell.MoveHit(e.Key == Key.Down ? 1 : -1);
            SearchResults.ScrollIntoView(shell.HitIndex);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && SearchBox.IsFocused)
        {
            LeaveSearch();
            e.Handled = true;
        }
    }

    // Avalonia moves focus only to a focusable control that was pressed, so a press on a list's empty space, the sidebar
    // or the status bar would leave the search box focused, wide and with its caret.
    void LeaveSearchOnPressElsewhere(object? sender, PointerPressedEventArgs e)
    {
        if (!SearchBox.IsFocused || e.Source is not Visual pressed) return;
        if (pressed == SearchBox || SearchBox.IsVisualAncestorOf(pressed)) return;
        if (SearchPopup.Child is { } results && (pressed == results || results.IsVisualAncestorOf(pressed))) return;
        if (pressed.GetSelfAndVisualAncestors().TakeWhile(v => v != this).OfType<InputElement>().Any(c => c.Focusable && c.IsEffectivelyEnabled)) return;
        LeaveSearch();
    }

    void LeaveSearch()
    {
        if (DataContext is ShellViewModel shell) shell.IsSearchOpen = false;
        FocusManager?.Focus(null);
    }

    void OpenSearchResult(object? sender, TappedEventArgs e)
    {
        if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is SearchHit hit && DataContext is ShellViewModel vm)
            vm.OpenHit(hit);
    }

    void DismissToast(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: Toast toast } && DataContext is ShellViewModel vm) vm.Notices.DismissToast(toast);
    }
}
