namespace Dockyard.Kind;

sealed record NodeImage(string Version, string Reference)
{
    public Version Number => System.Version.Parse(Version.TrimStart('v'));
}
