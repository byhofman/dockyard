using System.Collections.ObjectModel;
using Avalonia.Threading;
using Dockyard.Dashboard.Features.Resources;
using Dockyard.Dashboard.Shell;
using Dockyard.Engine;

namespace Dockyard.Dashboard.Features.Containers;

sealed class LogsViewModel : Observable, IDisposable
{
    readonly LogBuffer buffer = new();
    readonly List<LogLine> incoming = [];
    readonly DispatcherTimer flushTimer;
    CancellationTokenSource? cts;
    bool follow = true, showTimestamps = DashboardSettings.Current.ShowLogTimestamps;
    string search = "";

    public LogsViewModel()
    {
        flushTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Background, (_, _) => Flush());
    }

    public ObservableCollection<LogRow> Rows { get; } = [];
    public event Action? ScrollToEndRequested;

    // The view brings the row nearest a moment to the top; it tells which moment its top row is at when a person scrolls.
    public event Action<DateTimeOffset>? ScrollToTimeRequested;
    public event Action<LogsViewModel, DateTimeOffset?, bool>? Scrolled;

    public void ScrollTo(DateTimeOffset moment) => ScrollToTimeRequested?.Invoke(moment);

    // moment: the time of the top row in view, null when no row there has one. atEnd: the newest row is in view.
    public void ReportScroll(DateTimeOffset? moment, bool atEnd) => Scrolled?.Invoke(this, moment, atEnd);

    public bool Follow
    {
        get => follow;
        set { if (Set(ref follow, value) && value) ScrollToEndRequested?.Invoke(); }
    }

    public bool ShowTimestamps
    {
        get => showTimestamps;
        set
        {
            if (!Set(ref showTimestamps, value)) return;
            Rebuild();
            Remember(value);
        }
    }

    // The next logs opened anywhere start the way these were left.
    static void Remember(bool timestamps)
    {
        if (DashboardSettings.Current.ShowLogTimestamps == timestamps) return;
        DashboardSettings.Current.ShowLogTimestamps = timestamps;
        DashboardSettings.Current.Save();
    }

    public string Search
    {
        get => search;
        set { if (Set(ref search, value ?? "")) Rebuild(); }
    }

    public void Start(DockerClient client, string id, bool tty) => Start(client, [new LogSource(id, tty, null)]);

    public void Start(DockerClient client, IReadOnlyList<LogSource> sources)
    {
        cts?.Cancel();
        cts = new CancellationTokenSource();
        lock (incoming) incoming.Clear();
        buffer.Clear();
        Rows.Clear();
        var token = cts.Token;
        foreach (var source in sources) _ = Task.Run(() => Pump(client, source, token), token);
        flushTimer.Start();
    }

    async Task Pump(DockerClient client, LogSource source, CancellationToken ct)
    {
        try
        {
            await foreach (var line in client.LogsAsync(source.Id, new LogOptions(Follow: true, Tail: 1000, Tty: source.Tty), ct).ConfigureAwait(false))
            {
                var text = line.Text;
                var entry = line with { Text = source.Prefix is null ? text : $"{source.Prefix} | {text}" };
                Receive(entry);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            var where = source.Prefix is null ? "" : $"{source.Prefix} | ";
            Receive(new LogLine(LogStream.Stderr, null, $"{where}Dockyard stopped reading these logs: {ex.Message}"));
        }
    }

    internal void Receive(LogLine line)
    {
        lock (incoming) incoming.Add(line);
    }

    internal void Flush()
    {
        List<LogLine> batch;
        lock (incoming)
        {
            if (incoming.Count == 0) return;
            batch = [.. incoming];
            incoming.Clear();
        }

        foreach (var line in batch)
        {
            buffer.Add(line);
            if (LogBuffer.Matches(line, search)) Rows.Add(ToRow(line));
        }
        var excess = Rows.Count - buffer.Capacity;
        for (var i = 0; i < excess; i++) Rows.RemoveAt(0);
        if (Follow) ScrollToEndRequested?.Invoke();
    }

    void Rebuild()
    {
        Rows.Clear();
        foreach (var line in buffer.Filtered(search)) Rows.Add(ToRow(line));
        if (Follow) ScrollToEndRequested?.Invoke();
    }

    LogRow ToRow(LogLine line) => new(
        AnsiLine.From(ShowTimestamps && line.Time is { } t ? $"{t.ToLocalTime():HH:mm:ss.fff}  {line.Text}" : line.Text),
        line.Stream == LogStream.Stderr,
        line.Time);

    public void Dispose()
    {
        flushTimer.Stop();
        cts?.Cancel();
        cts?.Dispose();
    }
}
