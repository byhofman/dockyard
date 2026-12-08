using System.Diagnostics;
using System.Text;

namespace Dockyard.Kind;

// Every command Dockyard runs for clusters and the CLI, docker, kind and helm alike: its exit code, its output and its
// error, as text in UTF-8, or the output copied to a stream as it is.
static class CliProcess
{
    // Starting a process can take half a second where antivirus scans each one, so it never blocks the caller's thread.
    public static Task<Process?> Launch(ProcessStartInfo psi) => Task.Run(() => Process.Start(psi));

    public static async Task<(int ExitCode, string Output, string Error)> Run(string exe, IReadOnlyList<string> args, Stream? input = null, Stream? output = null,
        IReadOnlyDictionary<string, string>? environment = null, Action<string>? onOutputLine = null, Action<string>? onErrorLine = null)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = input is not null,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = output is null ? Encoding.UTF8 : null,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        foreach (var (key, value) in environment ?? new Dictionary<string, string>()) psi.Environment[key] = value;
        using var process = await Launch(psi) ?? throw new InvalidOperationException($"Could not start {Path.GetFileNameWithoutExtension(exe)}");
        var error = Lines(process.StandardError, onErrorLine);
        var text = output is null ? Lines(process.StandardOutput, onOutputLine) : Task.FromResult("");
        var copied = output is null ? Task.CompletedTask : process.StandardOutput.BaseStream.CopyToAsync(output);
        if (input is not null)
        {
            await input.CopyToAsync(process.StandardInput.BaseStream);
            process.StandardInput.Close();
        }
        await copied;
        await process.WaitForExitAsync();
        return (process.ExitCode, await text, await error);
    }

    static async Task<string> Lines(StreamReader reader, Action<string>? onLine)
    {
        if (onLine is null) return await reader.ReadToEndAsync();
        var text = new StringBuilder();
        while (await reader.ReadLineAsync() is { } line)
        {
            text.Append(line).Append('\n');
            onLine(line);
        }
        return text.ToString();
    }
}
