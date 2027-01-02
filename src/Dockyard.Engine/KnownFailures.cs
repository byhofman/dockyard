using System.ComponentModel;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace Dockyard.Engine;

// The failures Dockyard expects and can say in words: the engine's and the agent's answers, the transport, the file
// system, a process that could not start, and the InvalidOperationException and ArgumentException Dockyard's own code
// throws with a sentence. Anything else is a bug, and its message alone says nothing useful.
public static partial class KnownFailures
{
    public const string Unexpected = "Something went wrong inside Dockyard";

    public static bool IsKnown(Exception e) => e is EngineUnavailableException or DockerException or DockerContextException
        or IOException or SocketException or HttpRequestException or TimeoutException or OperationCanceledException
        or UnauthorizedAccessException or Win32Exception or InvalidOperationException or ArgumentException
        && e is not (ObjectDisposedException or ArgumentNullException or ArgumentOutOfRangeException);

    // A known failure in words a person can act on; null for a failure that is not known, whose detail belongs in a log.
    public static string? Plain(Exception e) => !IsKnown(e) ? null : e switch
    {
        // With a status it is Dockyard's own (Downloads.EnsureSuccess; the engine's are DockerException); with an inner
        // exception it is the transport's, which says nothing a person can use.
        HttpRequestException { StatusCode: not null } => e.Message,
        HttpRequestException { InnerException: { } inner } when IsKnown(inner) && inner is not HttpRequestException => Plain(inner),
        HttpRequestException { InnerException: not null } => "The server could not be reached. Check the network connection.",
        SocketException { SocketErrorCode: SocketError.ConnectionRefused } => "Nothing answered: the connection was refused.",
        SocketException { SocketErrorCode: SocketError.TimedOut } => "It did not answer in time.",
        SocketException { SocketErrorCode: SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain } =>
            "The name could not be found. Check the network connection.",
        SocketException { SocketErrorCode: SocketError.AccessDenied } => "Access to the connection was denied.",
        TimeoutException or OperationCanceledException => "It did not answer in time.",
        Win32Exception { NativeErrorCode: FileNotFound } and not SocketException when StartedFile().Match(e.Message) is { Success: true } start =>
            NotStarted(start.Groups["file"].Value),
        Win32Exception { NativeErrorCode: AccessDenied or BlockedAsVirus } and not SocketException
            when OperatingSystem.IsWindows() && StartedFile().Match(e.Message) is { Success: true } start => DefenderHelp.NotStarted(start.Groups["file"].Value),
        // dockerd unpacks a Windows image's layers through hcsshim, which Controlled Folder Access stops.
        DockerException when e.Message.Contains("hcsshim::", StringComparison.Ordinal) && e.Message.Contains("Access is denied", StringComparison.Ordinal) =>
            $"{e.Message.TrimEnd('.', ' ', '\n')}. {DefenderHelp.EngineFoldersBlocked(@"C:\Program Files\Docker\dockerd.exe")}",
        _ => e.Message,
    };

    // ERROR_FILE_NOT_FOUND on Windows, ENOENT on Linux and macOS.
    const int FileNotFound = 2;

    // ERROR_ACCESS_DENIED, which an attack surface reduction rule gives, and ERROR_VIRUS_INFECTED.
    const int AccessDenied = 5;
    const int BlockedAsVirus = 225;

    // Process.Start names the file only in its message.
    [GeneratedRegex("^An error occurred trying to start process '(?<file>[^']+)'")]
    private static partial Regex StartedFile();

    static string NotStarted(string file) => $"{Path.GetFileNameWithoutExtension(file)} could not be started: "
        + (Path.IsPathRooted(file) ? $"{file} does not exist." : "it is not installed or not on PATH.");
}
