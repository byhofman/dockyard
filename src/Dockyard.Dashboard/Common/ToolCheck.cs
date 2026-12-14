using System.Diagnostics;
using Dockyard.Kind;

namespace Dockyard.Dashboard.Common;

// The dashboard talks to the engine itself, but compose projects, terminals and the build history go through the docker
// command and its compose and buildx plugins, which Tools installs as components and can leave out.
sealed class ToolCheck : Observable
{
    bool hasDocker = true;
    bool hasCompose = true;
    bool hasBuildx = true;
    Task? running;
    readonly Func<string[], Task<bool>> answers;

    readonly TimeSpan retryAfter;

    public ToolCheck(Func<string[], Task<bool>>? answers = null, TimeSpan? retryAfter = null)
    {
        this.answers = answers ?? Answers;
        this.retryAfter = retryAfter ?? TimeSpan.FromSeconds(3);
    }

    public bool HasDocker { get => hasDocker; private set { if (Set(ref hasDocker, value)) Raise(nameof(Hint), nameof(HasHint)); } }
    public bool HasCompose { get => hasCompose; private set { if (Set(ref hasCompose, value)) Raise(nameof(Hint), nameof(HasHint)); } }
    public bool HasBuildx { get => hasBuildx; private set { if (Set(ref hasBuildx, value)) Raise(nameof(Hint), nameof(HasHint)); } }

    public string Hint => Missing(HasDocker, HasCompose, HasBuildx) is { Length: > 0 } missing && LastError.Length > 0 ? $"{missing} ({LastError})" : Missing(HasDocker, HasCompose, HasBuildx);
    public bool HasHint => Hint.Length > 0;

    public static string Missing(bool docker, bool compose, bool buildx) =>
        !docker ? "The docker command is not installed, so compose projects, terminals and builds are unavailable. Add the Docker CLI in Settings › Updates & components."
        : !compose && !buildx ? "Docker Compose and Docker Buildx are not installed. Add them in Settings › Updates & components."
        : !compose ? "Docker Compose is not installed, so compose projects cannot be started or changed. Add it in Settings › Updates & components."
        : !buildx ? "Docker Buildx is not installed, so the build history is unavailable. Add it in Settings › Updates & components."
        : "";

    public Task Refresh() => running is { IsCompleted: false } ? running : running = Check();

    // The last answer, or a new one when there is none yet or it is older than maxAge: each check starts three processes.
    public Task Current(TimeSpan? maxAge = null) =>
        running is not null && (maxAge is not { } age || DateTime.UtcNow - checkedAt < age) ? running : Refresh();

    DateTime checkedAt;

    async Task Check()
    {
        checkedAt = DateTime.UtcNow;
        LastError = "";
        var docker = await answers(["--version"]);
        // An update that replaces docker, or fails half way, leaves it unrunnable for a moment, and Defender scans a new
        // process: a second look keeps a command that is there from being reported as not installed.
        if (!docker)
        {
            await Task.Delay(retryAfter);
            docker = await answers(["--version"]);
        }
        HasDocker = docker;
        var compose = docker ? answers(["compose", "version"]) : Task.FromResult(false);
        var buildx = docker ? answers(["buildx", "version"]) : Task.FromResult(false);
        HasCompose = await compose;
        HasBuildx = await buildx;
        Raise(nameof(Hint));
    }

    // What docker said when a plugin check failed, shown with the hint so a plugin it cannot find says why.
    static string LastError = "";

    static async Task<bool> Answers(string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo(DockerCli.Path()) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var process = await CliProcess.Launch(psi);
            if (process is null) return false;
            var error = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await process.WaitForExitAsync(timeout.Token);
            if (process.ExitCode != 0) LastError = $"{DockerCli.Path()} {string.Join(' ', args)}: {(await error).Trim()}";
            return process.ExitCode == 0;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or OperationCanceledException) { return false; }
    }
}
