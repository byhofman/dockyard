namespace Dockyard.Engine;

public static class PortNumber
{
    public const int Max = 65535;

    public static bool IsValid(int port) => port is >= 1 and <= Max;
}
