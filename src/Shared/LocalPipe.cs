using System.IO.Pipes;
using System.Security.Principal;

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

    public static void Serve(string name, Action<string> onLine)
    {
        new Thread(() =>
        {
            while (true)
            {
                try
                {
                    using var pipe = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly);
                    pipe.WaitForConnection();
                    using var reader = new StreamReader(pipe);
                    if (reader.ReadLine() is { } line) onLine(line.Trim());
                }
                // On Windows a name another process still holds is UnauthorizedAccessException, not IOException; on this
                // thread anything uncaught ends the process, so every failure waits and tries again.
                catch (Exception) { Thread.Sleep(200); }
            }
        }) { IsBackground = true, Name = "Dockyard.Pipe." + name }.Start();
    }
}
