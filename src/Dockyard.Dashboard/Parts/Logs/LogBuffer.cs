using Dockyard.Dashboard.Common;
using Dockyard.Engine;

namespace Dockyard.Dashboard.Parts.Logs;

sealed class LogBuffer(int capacity = LogBuffer.Streamed)
{
    public const int Streamed = 10_000;

    // Every line of a log file, of which at most LogFileReader.MaxBytes is read.
    public const int OfFile = 200_000;

    readonly Queue<LogLine> lines = new();

    public int Capacity { get; set; } = capacity;
    public int Count => lines.Count;
    public IEnumerable<LogLine> Lines => lines;

    public bool Add(LogLine line)
    {
        var dropped = false;
        if (lines.Count == Capacity)
        {
            lines.Dequeue();
            dropped = true;
        }
        lines.Enqueue(line);
        return dropped;
    }

    public void Clear() => lines.Clear();

    public List<LogLine> Filtered(string? search) => string.IsNullOrEmpty(search)
        ? lines.ToList()
        : lines.Where(l => Matches(l, search)).ToList();

    public static bool Matches(LogLine line, string? search) =>
        string.IsNullOrEmpty(search) || TerminalText.Plain(line.Text).Contains(search, StringComparison.OrdinalIgnoreCase);
}
