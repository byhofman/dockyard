namespace Dockyard.Agent.Tests;

static class LinuxOnly
{
    // Seen on Windows (about 1 in 500 under load): a Unix socket that gets data and its end while a read waits on it
    // hands over the data but never the end, so a pipe through the docker proxy hangs until TCP gives up.
    public const string UnixSocketEnd = "The agent only runs on Linux, and on Windows a Unix socket can lose its end-of-stream while a read waits on it";
}
