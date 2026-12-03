using System.Diagnostics;
using System.Text;

namespace Dockyard.InstallTests;

public static class Sh
{
    public static async Task<Result> Run(string file, IEnumerable<string> args, IDictionary<string, string?>? env = null, string? input = null, int seconds = 1200)
    {
        var start = new ProcessStartInfo(file)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = input is not null,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        foreach (var (key, value) in env ?? new Dictionary<string, string?>())
        {
            if (value is null) start.Environment.Remove(key); else start.Environment[key] = value;
        }
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"{file} did not start");
        var output = new StringBuilder();
        void Add(string? line) { if (line is not null) lock (output) output.AppendLine(line); }
        process.OutputDataReceived += (_, e) => Add(e.Data);
        process.ErrorDataReceived += (_, e) => Add(e.Data);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        if (input is not null) { await process.StandardInput.WriteAsync(input); process.StandardInput.Close(); }
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        try { await process.WaitForExitAsync(limit.Token); }
        catch (OperationCanceledException)
        {
            process.Kill(true);
            throw new TimeoutException($"{file} {string.Join(' ', args)} did not return within {seconds} s:\n{output}");
        }
        process.WaitForExit();
        return new Result(process.ExitCode, output.ToString().Replace("\0", "").Trim());
    }

    public static Task<Result> Run(string file, params string[] args) => Run(file, args, null);

    public static async Task<Result> Ok(string file, params string[] args)
    {
        var result = await Run(file, args, null);
        Assert.True(result.Exit == 0, $"{file} {string.Join(' ', args)}: {result}");
        return result;
    }

    public static async Task Until(Func<Task<bool>> condition, string what, int seconds = 120)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (!await condition())
        {
            if (DateTime.UtcNow > until) throw new TimeoutException($"{what} did not happen within {seconds} s");
            await Task.Delay(2000);
        }
    }
}
