using Dockyard.Hosts;

namespace Dockyard.Dashboard.Shell;

static class EngineSwitch
{
    public static string Name(EngineId engine) => engine == EngineId.Windows ? "Windows" : "Linux";

    public static EngineId Other(EngineId engine) => engine == EngineId.Windows ? EngineId.Linux : EngineId.Windows;

    public static string Message(EngineId engine, bool stopsOther)
    {
        var other = Name(Other(engine));
        return $"The dashboard, the docker CLI and tools that follow the docker context then use the {Name(engine)} engine. "
            + (stopsOther
                ? $"The {other} engine stops, and its running containers with it. That is set in Settings."
                : $"The {other} engine keeps running.");
    }
}
