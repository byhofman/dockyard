using Dockyard.Core;

namespace Dockyard.Hosts;

public sealed record EngineInfo(EngineId Engine, string Name, string Title, string Subtitle, string Context, string Endpoint, Component? Component = null)
{
    public string Id => EngineIds.Name(Engine);
}
