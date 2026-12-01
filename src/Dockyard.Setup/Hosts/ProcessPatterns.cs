using System.Text.RegularExpressions;

namespace Dockyard.Hosts;

// pgrep -f and pkill -f match a POSIX extended regular expression anywhere in the whole command line, arguments included.
static class ProcessPatterns
{
    // One of these executables, by its whole path, with or without arguments.
    public static string Executable(params string[] paths) =>
        "^" + (paths.Length == 1 ? Ere(paths[0]) : "(" + string.Join('|', paths.Select(Ere)) + ")") + "( |$)";

    public static string Ere(string text) => Regex.Replace(text, @"[\\.\[\]()*+?{}|^$]", @"\$0");
}