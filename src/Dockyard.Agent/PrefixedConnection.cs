namespace Dockyard.Agent;

// A connection whose first bytes were already read: they are read again first.
sealed class PrefixedConnection(IConnection inner, byte[] prefix) : IConnection
{
    public Stream Stream { get; } = new PrefixedStream(inner.Stream, prefix);

    public void ShutdownSend() => inner.ShutdownSend();

    public void Dispose() => inner.Dispose();
}
