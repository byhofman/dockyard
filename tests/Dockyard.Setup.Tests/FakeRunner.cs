using System.Diagnostics;
using Dockyard.Core;

namespace Dockyard.Setup.Tests;

sealed class FakeRunner : ICommandRunner
{
    readonly Queue<ShellResult> results = new();

    public List<string> Commands { get; } = [];

    public FakeRunner Returns(string output, int exitCode = 0)
    {
        results.Enqueue(new ShellResult(exitCode, output, ""));
        return this;
    }

    public Task<ShellResult> Run(string file, params string[] args)
    {
        Commands.Add(Describe(file, args));
        return Task.FromResult(results.Count > 0 ? results.Dequeue() : new ShellResult(0, "", ""));
    }

    public Process Spawn(string file, params string[] args)
    {
        Commands.Add(Describe(file, args));
        throw new NotSupportedException("Spawn is not faked");
    }

    static string Describe(string file, string[] args) => string.Join(' ', [file, .. args]);
}
