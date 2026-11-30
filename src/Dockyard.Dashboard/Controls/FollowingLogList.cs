using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dockyard.Dashboard.Features.Containers;

namespace Dockyard.Dashboard.Controls;

// A log's rows that keep the newest in view while its log follows, for logs shown in a template. Either a container's
// Logs, or, with FollowsItems, any ItemsSource that grows. A container's log also says where a person scrolled it to,
// and goes to a moment it is asked for.
sealed class FollowingLogList : ListBox
{
    public static readonly StyledProperty<LogsViewModel?> LogsProperty = AvaloniaProperty.Register<FollowingLogList, LogsViewModel?>(nameof(Logs));
    public static readonly StyledProperty<bool> FollowsItemsProperty = AvaloniaProperty.Register<FollowingLogList, bool>(nameof(FollowsItems));

    ScrollViewer? viewer;
    // Set while this list scrolls itself, so that only a person's scrolling is reported.
    bool scrollingItself;

    public FollowingLogList() => AddHandler(ScrollViewer.ScrollChangedEvent, OnScrollChanged);

    protected override Type StyleKeyOverride => typeof(ListBox);

    public LogsViewModel? Logs { get => GetValue(LogsProperty); set => SetValue(LogsProperty, value); }
    public bool FollowsItems { get => GetValue(FollowsItemsProperty); set => SetValue(FollowsItemsProperty, value); }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        viewer = e.NameScope.Find<ScrollViewer>("PART_ScrollViewer");
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ItemsSourceProperty)
        {
            if (change.OldValue is INotifyCollectionChanged old) old.CollectionChanged -= ItemsGrew;
            if (change.NewValue is INotifyCollectionChanged grows) grows.CollectionChanged += ItemsGrew;
            if (FollowsItems) ScrollToEnd();
            return;
        }
        if (change.Property != LogsProperty) return;
        if (change.OldValue is LogsViewModel oldLogs) Unsubscribe(oldLogs);
        if (change.NewValue is LogsViewModel logs)
        {
            ItemsSource = logs.Rows;
            Subscribe(logs);
        }
    }

    void Subscribe(LogsViewModel logs)
    {
        Unsubscribe(logs);
        logs.ScrollToEndRequested += ScrollToEnd;
        logs.ScrollToTimeRequested += ScrollToTime;
    }

    void Unsubscribe(LogsViewModel logs)
    {
        logs.ScrollToEndRequested -= ScrollToEnd;
        logs.ScrollToTimeRequested -= ScrollToTime;
    }

    void ItemsGrew(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (FollowsItems && e.Action == NotifyCollectionChangedAction.Add) Dispatcher.UIThread.Post(ScrollToEnd, DispatcherPriority.Background);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (Logs is { } logs) Unsubscribe(logs);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (Logs is { } logs) Subscribe(logs);
        if (FollowsItems) Dispatcher.UIThread.Post(ScrollToEnd, DispatcherPriority.Background);
    }

    void ScrollToEnd()
    {
        if (ItemCount > 0 && this.IsAttachedToVisualTree()) ScrollItself(() => ScrollIntoView(ItemCount - 1));
    }

    // The row nearest the moment at the top, as far as the list goes.
    void ScrollToTime(DateTimeOffset moment)
    {
        if (Logs is not { } logs || !this.IsAttachedToVisualTree() || LogTimes.Nearest(logs.Rows, moment) is not { } index) return;
        ScrollItself(() =>
        {
            ScrollIntoView(index);
            UpdateLayout();
            if (viewer is not null && ContainerFromIndex(index) is { } row && row.TranslatePoint(default, viewer) is { } at)
                viewer.Offset = viewer.Offset.WithY(viewer.Offset.Y + at.Y);
        });
    }

    // The layout runs before a background job, so the scroll events of this change have passed by then.
    void ScrollItself(Action scroll)
    {
        scrollingItself = true;
        scroll();
        Dispatcher.UIThread.Post(() => scrollingItself = false, DispatcherPriority.Background);
    }

    void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        // Rows coming in or dropping out of a full buffer change the extent; only a person moves the offset without it.
        if (scrollingItself || Logs is not { } logs || viewer is null || e.OffsetDelta.Y == 0 || e.ExtentDelta.Y != 0) return;
        int top = int.MaxValue, bottom = -1;
        foreach (var row in GetRealizedContainers())
        {
            var index = IndexFromContainer(row);
            if (index < 0 || row.TranslatePoint(default, viewer) is not { } at) continue;
            if (at.Y + row.Bounds.Height <= 0 || at.Y >= viewer.Viewport.Height) continue;
            top = Math.Min(top, index);
            bottom = Math.Max(bottom, index);
        }
        var atEnd = viewer.Offset.Y + viewer.Viewport.Height >= viewer.Extent.Height - 1;
        logs.ReportScroll(bottom < 0 ? null : LogTimes.From(logs.Rows, top, bottom), atEnd);
    }
}
