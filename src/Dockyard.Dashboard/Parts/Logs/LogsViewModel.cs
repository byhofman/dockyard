using System.Collections.ObjectModel;
using Avalonia.Threading;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Controls;
using Dockyard.Engine;
using Dockyard.Setup;

namespace Dockyard.Dashboard.Parts.Logs;

sealed class LogsViewModel : Observable, IFollowedLog, IDisposable
{
    readonly LogBuffer buffer = new();
    readonly List<LogLine> incoming = [];
    readonly DispatcherTimer flushTimer;
    CancellationTokenSource? cts;
    Action? restart;
    Func<IReadOnlyList<EngineLogFile>>? list;
    IReadOnlyList<EngineLogFile> files = [];
    EngineLogFile? file;
    int reading;
    bool started;
    bool follow = true, showTimestamps = DashboardSettings.Current.ShowLogTimestamps;
    string search = "";
    string? problem, problemDetail;

    public LogsViewModel()
    {
        flushTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Background, (_, _) => Flush());
        RetryCommand = new Command(() => { restart?.Invoke(); return Task.CompletedTask; });
        Rows.CollectionChanged += (_, _) => { if (Rows.Count <= 1) RaiseEmpty(); };
    }

    readonly LogRows rows = new();
    public ObservableCollection<LogRow> Rows => rows;
    public event Action? ScrollToEndRequested;

    // The view brings the row nearest a moment to the top; it tells which moment its top row is at when a person scrolls.
    public event Action<DateTimeOffset>? ScrollToTimeRequested;
    public event Action<LogsViewModel, DateTimeOffset?, bool>? Scrolled;

    public void ScrollTo(DateTimeOffset moment) => ScrollToTimeRequested?.Invoke(moment);

    // Scrolling away from the newest line stops following, and scrolling back to it follows again.
    public void ReportScroll(DateTimeOffset? moment, bool atEnd)
    {
        Follow = atEnd;
        Scrolled?.Invoke(this, moment, atEnd);
    }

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

    public bool IsEmpty => Rows.Count == 0;

    public string EmptyText =>
        buffer.Count > 0 ? "No lines match the filter."
        : !started || reading > 0 ? "No output yet."
        : HasProblem ? "" : "Nothing was logged.";

    // Why reading the logs stopped, in plain words, and what the engine said.
    public string? Problem { get => problem; private set { if (Set(ref problem, value)) Raise(nameof(HasProblem), nameof(EmptyText)); } }
    public string? ProblemDetail { get => problemDetail; private set => Set(ref problemDetail, value); }
    public bool HasProblem => problem is not null;
    public Command RetryCommand { get; }

    void RaiseEmpty() => Raise(nameof(IsEmpty), nameof(EmptyText));

    public void Start(DockerClient client, string id, bool tty) => Start(client, [new LogSource(id, tty, null)]);

    public void Start(DockerClient client, IReadOnlyList<LogSource> sources) =>
        Begin(() => Start(client, sources), [.. sources.Select(s => (Func<CancellationToken, Task>)(ct => Pump(client, s, ct)))]);

    internal static TimeSpan FilePoll { get; set; } = TimeSpan.FromSeconds(1);

    // Log files to choose from, of which one is shown.
    public IReadOnlyList<EngineLogFile> Files { get => files; private set { if (Set(ref files, value)) Raise(nameof(HasFiles)); } }
    public bool HasFiles => files.Count > 0;

    public EngineLogFile? File
    {
        get => file;
        set
        {
            if (value is null || !Set(ref file, value)) return;
            Read(value);
        }
    }

    public void Show(Func<IReadOnlyList<EngineLogFile>> list)
    {
        this.list = list;
        Files = list();
        file = null;
        File = Files.FirstOrDefault();
    }

    // Before one is chosen: an engine that started again meanwhile moved each run's log to another name.
    public void RefreshFiles()
    {
        if (list is null) return;
        var chosen = file?.Title;
        Files = list();
        file = Files.FirstOrDefault(f => f.Title == chosen);
        Raise(nameof(File));
    }

    void Read(EngineLogFile file) => Begin(() => Read(file), [ct => PumpFile(file, ct)], LogBuffer.OfFile);

    void Begin(Action again, IReadOnlyList<Func<CancellationToken, Task>> pumps, int capacity = LogBuffer.Streamed)
    {
        cts?.Cancel();
        cts = new CancellationTokenSource();
        restart = again;
        lock (incoming) incoming.Clear();
        buffer.Clear();
        buffer.Capacity = capacity;
        Rows.Clear();
        Problem = null;
        ProblemDetail = null;
        started = true;
        reading = pumps.Count;
        RaiseEmpty();
        var token = cts.Token;
        foreach (var pump in pumps) _ = Task.Run(() => pump(token), token);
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
            Dispatcher.UIThread.Post(() => Ended(ct));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (ct.IsCancellationRequested) return;
                Failed(source.Prefix, Failures.Explain(ex, "logs"));
                Ended(ct);
            });
        }
    }

    async Task PumpFile(EngineLogFile file, CancellationToken ct)
    {
        try
        {
            await foreach (var line in LogFileReader.Read(file.Path, file.IsLive, FilePoll, ct).ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();
                if (line is { } read) Receive(read);
                else Dispatcher.UIThread.Post(() => Ended(ct));
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (ct.IsCancellationRequested) return;
                Failed(null, Failures.Explain(ex, "logs"));
                Ended(ct);
            });
        }
    }

    void Ended(CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return;
        reading = Math.Max(0, reading - 1);
        Flush();
        RaiseEmpty();
    }

    internal void Failed(string? source, string detail)
    {
        Problem = source is null ? "Dockyard stopped reading these logs." : $"Dockyard stopped reading the logs of {source}.";
        ProblemDetail = detail;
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

        if (batch.Count > RedrawFrom)
        {
            foreach (var line in batch) buffer.Add(line);
            Rebuild();
            return;
        }
        foreach (var line in batch)
        {
            buffer.Add(line);
            if (LogBuffer.Matches(line, search)) Rows.Add(ToRow(line));
        }
        var excess = Rows.Count - buffer.Capacity;
        for (var i = 0; i < excess; i++) Rows.RemoveAt(0);
        RaiseEmpty();
        if (Follow) ScrollToEndRequested?.Invoke();
    }

    // From here on telling the list once is quicker than once a line.
    const int RedrawFrom = 1000;

    void Rebuild()
    {
        rows.Replace(buffer.Filtered(search).Select(ToRow));
        RaiseEmpty();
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
        cts = null;
        reading = 0;
    }
}
