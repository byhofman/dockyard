using System.IO.Pipes;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Dockyard.Engine;

namespace Dockyard.Shared;

static class LocalPipe
{
    public static string DashboardName => $"dockyard-dashboard-{Environment.UserName}";

    // What servers and clients give .NET for a name. On Unix that is the socket's path: .NET would make it CoreFxPipe_<name>
    // in the temp directory, but a socket's path holds at most 104 bytes on macOS, whose temp directory alone takes about 50,
    // and a server on a path that does not fit never listens. Such a name gets a short path of its own there instead.
    public static string Address(string name)
    {
        if (OperatingSystem.IsWindows()) return name;
        var path = Path.Combine(Path.GetTempPath(), "CoreFxPipe_" + name);
        return Fits(path) ? path : Path.Combine(Path.GetTempPath(), "CoreFxPipe_" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(name)))[..16]);
    }

    static bool Fits(string socketPath)
    {
        try
        {
            _ = new UnixDomainSocketEndPoint(socketPath);
            return true;
        }
        catch (ArgumentOutOfRangeException) { return false; }
    }

    // On Unix the name is a socket file, which a server killed hard leaves behind (#444), so only a connection proves a
    // listener. Servers read a connection that sends nothing as no line.
    public static bool Exists(string name) => OperatingSystem.IsWindows() ? Present(name) : Listens(Address(name));

    // On Windows the name is looked up with WaitNamedPipe, which fails with file-not-found only when no instance exists and
    // connects to none: File.Exists would open it, taking the server's waiting instance, and the \\.\pipe\ listing skips a
    // live name now and then while other pipes come and go.
    // On Unix only the socket file: enough before connecting anyway, where a probe would take an instance a sender at the
    // same time waits for, and a stale file only costs the sender its timeout.
    internal static bool Present(string name) =>
        OperatingSystem.IsWindows() ? WaitNamedPipe(@"\\.\pipe\" + name, 1) || Marshal.GetLastPInvokeError() != FileNotFound : File.Exists(Address(name));

    internal static bool Listens(string socketPath)
    {
        if (!File.Exists(socketPath)) return false;
        using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            // A Unix socket connects or is refused at once; a full backlog is a busy listener, which is still there.
            socket.Blocking = false;
            socket.Connect(new UnixDomainSocketEndPoint(socketPath));
            return true;
        }
        catch (SocketException e) when (e.SocketErrorCode is SocketError.WouldBlock or SocketError.TryAgain or SocketError.InProgress) { return true; }
        catch (SocketException) { return false; }
    }

    const int FileNotFound = 2;

    [DllImport("kernel32.dll", EntryPoint = "WaitNamedPipeW", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool WaitNamedPipe(string name, uint timeoutMs);

    // On Windows, CurrentUserOnly compares the pipe's owner with the token's default owner, which is BUILTIN\Administrators
    // in an elevated process, so an elevated client never reached this user's own servers. Clients check the owner
    // themselves instead: this user, or Administrators, which only an administrator can make a pipe's owner.
    public static PipeOptions ClientOptions => OperatingSystem.IsWindows() ? PipeOptions.None : PipeOptions.CurrentUserOnly;

    public static void CheckOwner(PipeStream pipe)
    {
        if (!OperatingSystem.IsWindows()) return;
        var owner = pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
        if (owner is not null && (WindowsIdentity.GetCurrent().User is { } user && owner.Equals(user) || owner.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid)))
            return;
        throw new UnauthorizedAccessException("The pipe is not owned by this user");
    }

    public static bool TrySend(string name, string line, int timeoutMs = 1000)
    {
        if (!Present(name)) return false;
        try
        {
            using var pipe = new NamedPipeClientStream(".", Address(name), PipeDirection.Out, ClientOptions);
            pipe.Connect(timeoutMs);
            CheckOwner(pipe);
            using var writer = new StreamWriter(pipe);
            writer.WriteLine(line);
            writer.Flush();
            return true;
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // log: the pipe's failures, once per stretch, and each line the handler failed on, with the handler's exception.
    // An instance always waits: the next one is made before a connected one is read or a failed one let go. On Linux the
    // socket closes with the last instance, and a client that connected meanwhile loses its line although it was sent.
    public static void Serve(string name, Action<string> onLine, Action<string> log)
    {
        new Thread(() =>
        {
            var failures = new FailureStretch(log, $"pipe {name}");
            NamedPipeServerStream? waiting = null;
            while (true)
            {
                string? line;
                try
                {
                    waiting ??= Listen(name);
                    using var pipe = waiting;
                    waiting = null;
                    try { pipe.WaitForConnection(); }
                    finally { waiting = Listen(name); }
                    failures.Recovered();
                    using var reader = new StreamReader(pipe);
                    line = reader.ReadLine()?.Trim();
                }
                // On Windows a name another process still holds is UnauthorizedAccessException, not IOException; on this
                // thread anything uncaught ends the process, so every failure waits and tries again.
                catch (Exception e)
                {
                    failures.Failed(e);
                    Thread.Sleep(200);
                    continue;
                }
                if (line is null) continue;
                try { onLine(line); }
                catch (Exception e) { log($"pipe {name}: '{line}' failed: {e}"); }
            }
        })
        { IsBackground = true, Name = "Dockyard.Pipe." + name }.Start();
    }

    // Two: the one being read and the one waiting.
    static NamedPipeServerStream Listen(string name) =>
        new(Address(name), PipeDirection.In, 2, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly);
}
