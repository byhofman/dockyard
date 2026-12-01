using Spectre.Console;

namespace Dockyard.Cli.Tests;

// The keys a person would press, one after the other.
sealed class ScriptedInput : IAnsiConsoleInput
{
    readonly Queue<ConsoleKeyInfo> keys = new();

    public void Press(ConsoleKey key, char c = '\0') => keys.Enqueue(new ConsoleKeyInfo(c, key, false, false, false));
    public bool IsKeyAvailable() => keys.Count > 0;
    public ConsoleKeyInfo? ReadKey(bool intercept) => keys.Count > 0 ? keys.Dequeue() : throw new InvalidOperationException("The prompt asked for more keys than the test pressed");
    public Task<ConsoleKeyInfo?> ReadKeyAsync(bool intercept, CancellationToken cancellationToken) => Task.FromResult(ReadKey(intercept));
}
