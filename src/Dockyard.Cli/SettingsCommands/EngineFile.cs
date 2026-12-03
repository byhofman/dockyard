using Dockyard.Setup;

namespace Dockyard.Cli;

static class EngineFile
{
    public static string Key(DockyardSetup setup, string? engine) => SettingDefinitions.EngineFilePrefix + (engine ?? setup.ActiveEngine());
}
