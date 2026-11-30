namespace Dockyard.Dashboard.Features.Containers;

sealed record LogRow(AnsiLine Line, bool IsError, DateTimeOffset? Time = null)
{
    public string Text => Line.Text;
}

// Finding a moment in a log's rows. They come in the order docker sent them, so their times rise; the few without one,
// such as a line saying the log stopped, are stepped over.
static class LogTimes
{
    // The row whose time is nearest to the moment, null when no row has a time.
    public static int? Nearest(IReadOnlyList<LogRow> rows, DateTimeOffset moment)
    {
        int lo = 0, hi = rows.Count - 1;
        int? after = null;
        while (lo <= hi)
        {
            var mid = lo + (hi - lo) / 2;
            if (TimedFrom(rows, mid, hi) is not { } timed)
            {
                hi = mid - 1;
                continue;
            }
            if (rows[timed].Time >= moment)
            {
                after = timed;
                hi = mid - 1;
            }
            else lo = timed + 1;
        }
        var before = TimedBefore(rows, after ?? rows.Count);
        if (after is null) return before;
        if (before is null) return after;
        return moment - rows[before.Value].Time!.Value <= rows[after.Value].Time!.Value - moment ? before : after;
    }

    // The time of the first row from index on that has one, up to last: what a log shows at that row.
    public static DateTimeOffset? From(IReadOnlyList<LogRow> rows, int index, int last) =>
        TimedFrom(rows, Math.Max(index, 0), Math.Min(last, rows.Count - 1)) is { } timed ? rows[timed].Time : null;

    static int? TimedFrom(IReadOnlyList<LogRow> rows, int index, int last)
    {
        for (var i = index; i <= last; i++) if (rows[i].Time is not null) return i;
        return null;
    }

    static int? TimedBefore(IReadOnlyList<LogRow> rows, int index)
    {
        for (var i = index - 1; i >= 0; i--) if (rows[i].Time is not null) return i;
        return null;
    }
}
