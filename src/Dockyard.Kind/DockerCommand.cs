namespace Dockyard.Kind;

static class DockerCommand
{
    public static Task<(int ExitCode, string Output, string Error)> Run(IReadOnlyList<string> args, Stream? input = null, Stream? output = null) =>
        CliProcess.Run(DockerCli.Path(), args, input, output);

    // An empty answer from a failed docker command is no answer: it fails with docker's error.
    public static async Task<string> Output(string what, IReadOnlyList<string> args)
    {
        var (exit, output, error) = await Run(args);
        return exit == 0 ? output : throw new InvalidOperationException($"Could not {what}: {(error.Trim() is { Length: > 0 } e ? e : $"docker exited with {exit}")}");
    }

    // docker inspect of an object that is not there.
    public static bool NoSuchObject(string error) => error.Contains("no such object", StringComparison.OrdinalIgnoreCase);
}
