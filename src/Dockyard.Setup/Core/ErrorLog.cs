namespace Dockyard.Core;

// A log of what went wrong in one of Dockyard's apps, where a person can find it to report it:
// %LOCALAPPDATA%\Dockyard\logs (~/.local/share on Linux, ~/Library/Application Support on macOS). Kept under 1 MB, with
// the one before as <file>.1. Writing never throws: a log that cannot be written must not become the failure.
public sealed class ErrorLog(string file)
{
    const long MaxBytes = 1024 * 1024;
    static readonly object gate = new();

    public static string Folder { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Dockyard", "logs");

    public static ErrorLog For(string app) => new(Path.Combine(Folder, $"{app}-errors.log"));

    public string File { get; } = file;

    // The whole exception, with its trace.
    public void Write(Exception e, string where) => Append($"{where} ({ThisApp.Current} {Shared.AppVersion.Current}, {Environment.OSVersion})\n{e}\n");

    public void Write(string line) => Append(line);

    void Append(string text)
    {
        try
        {
            lock (gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(File)!);
                var info = new FileInfo(File);
                if (info.Exists && info.Length > MaxBytes) System.IO.File.Move(File, File + ".1", overwrite: true);
                System.IO.File.AppendAllText(File, $"{DateTimeOffset.Now:O} {text}\n");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
