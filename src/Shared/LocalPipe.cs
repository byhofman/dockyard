using System.IO.Pipes;
using System.Security.Principal;
using Dockyard.Engine;

namespace Dockyard.Shared;

static class LocalPipe
{
    public static string DashboardName => $"dockyard-dashboard-{Environment.UserName}";

    // .NET maps named pipes to unix sockets named CoreFxPipe_<name> in the temp directory. On Windows the name is looked up
    // in the pipe listing: File.Exists would open it, taking the server's waiting instance, so a request right after found
    // none.
    public static bool Exists(string name) => OperatingSystem.IsWindows()
        ? Directory.EnumerateFiles(@"\\.\pipe\").Contains(@"\\.\pipe\" + name, StringComparer.OrdinalIgnoreCase)
        : File.Exists(Path.Combine(Path.GetTempPath(), "CoreFxPipe_" + name));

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
        if (!Exists(name)) return false;
        try
        {
            using var pipe = new NamedPipeClientStream(".", name, PipeDirection.Out, ClientOptions);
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
    public static void Serve(string name, Action<string> onLine, Action<string> log)
    {
        new Thread(() =>
        {
            var failures = new FailureStretch(log, $"pipe {name}");
            while (true)
            {
                string? line;
                try
                {
                    using var pipe = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly);
                    pipe.WaitForConnection();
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
        }) { IsBackground = true, Name = "Dockyard.Pipe." + name }.Start();
    }
}
