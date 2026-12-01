using System.Reflection;

namespace Dockyard.Shared;

// The version an app shows, reports and prints for --version: the informational version without its build metadata.
// Setup reads --version on macOS and Linux to compare what is installed with the releases, so its form is a contract.
static class AppVersion
{
    public const string Unknown = "0.0.0";

    // The running app's.
    public static string Current => Of(Assembly.GetEntryAssembly());

    public static string Of(Assembly? assembly) => From(assembly?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);

    public static string From(string? informationalVersion) => (informationalVersion ?? Unknown).Split('+')[0];
}
