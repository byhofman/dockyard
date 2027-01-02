using System.Runtime.CompilerServices;
using System.Text;
using Dockyard.Engine;

namespace Dockyard.Dashboard.Parts.Logs;

// The lines of a log file, from its last few megabytes on; a live one is followed, also when it is started afresh.
static class LogFileReader
{
    public const int MaxBytes = 4 * 1024 * 1024;

    // A null is the moment everything there was has been read.
    public static async IAsyncEnumerable<LogLine?> Read(string path, bool follow, TimeSpan poll, [EnumeratorCancellation] CancellationToken ct)
    {
        var decoder = Encoding.UTF8.GetDecoder();
        var pending = new StringBuilder();
        long? at = null;
        var born = default(DateTime);
        while (true)
        {
            var bytes = Array.Empty<byte>();
            try
            {
                await using var file = new FileStream(path, new FileStreamOptions { Share = FileShare.ReadWrite | FileShare.Delete, Options = FileOptions.Asynchronous });
                // On a Mac each run's log is a new file, which can already be as long as the last one was. Elsewhere a file's
                // creation time says less: Windows gives a new file that of the one it replaces.
                var made = OperatingSystem.IsMacOS() ? File.GetCreationTimeUtc(file.SafeFileHandle) : default;
                if (at is null || file.Length < at || made != born)
                {
                    at = Math.Max(0, file.Length - MaxBytes);
                    decoder.Reset();
                    if (pending.Length > 0) pending.Append('\n');
                }
                born = made;
                file.Position = at.Value;
                bytes = new byte[Math.Min(MaxBytes, file.Length - at.Value)];
                var read = await file.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, ct);
                bytes = bytes[..read];
                at += read;
            }
            catch (FileNotFoundException) when (at is not null) { at = 0; }

            var chars = new char[Encoding.UTF8.GetMaxCharCount(bytes.Length)];
            pending.Append(chars, 0, decoder.GetChars(bytes, chars, flush: false));
            var lines = pending.ToString().Split('\n');
            pending.Clear();
            foreach (var line in lines[..^1]) yield return Line(line);
            // A crash can end a log in the middle of a line, so what has not grown is shown as it is.
            if (bytes.Length == 0 || !follow)
            {
                if (lines[^1].Length > 0) yield return Line(lines[^1]);
            }
            else pending.Append(lines[^1]);
            yield return null;
            if (!follow) yield break;
            await Task.Delay(poll, ct);
        }
    }

    static LogLine Line(string text) => new(LogStream.Stdout, null, text.TrimEnd('\r'));
}
